#!/usr/bin/env python3
# -*- coding: utf-8 -*-

# Bytecoin (BCN) in BasicSwap's own test harness. bcn-p2p, TEST VERSION.
# Distributed under the MIT software license.
#
# Full adaptor-signature swaps BTC <-> BCN between BasicSwap clients, built like
# tests/basicswap/extended/test_wow.py: BaseTest (test_xmr.py) starts Particl and
# Bitcoin regtest nodes and three BasicSwap clients; this class adds one isolated
# BCN --net=test bytecoind that all three clients share (each has its own walletd).
#
# Copy to tests/basicswap/extended/test_bcn.py and run from the repo root:
#   BCN_BINDIR=/path/to/bin TEST_DIR=/dev/shm/bsxbcn \
#     pytest -v -s tests/basicswap/extended/test_bcn.py
# BCN_BINDIR must hold bytecoind, minerd and a walletd with the bcn-p2p 0002 patch.

import logging
import os
import subprocess
import threading
import time

from basicswap.basicswap import BidStates, Coins, SwapTypes
from basicswap.interface.bcn.walletd import json_rpc
from tests.basicswap.util.common import wait_for_bid, wait_for_offer
from tests.basicswap.test_xmr import BaseTest, TEST_DIR, pause_event, test_delay_event
from tests.basicswap.extended.test_dcr import (
    run_test_ads_success_path,
    run_test_ads_both_refund,
    run_test_ads_swipe_refund,
)

BCN_BINDIR = os.path.expanduser(os.getenv("BCN_BINDIR", "~/bcn-bin"))
BCN_RPC_PORT = 29081
BCN_P2P_PORT = 29080
BCN_WALLET_BASE_PORT = 29070  # main walletd of client i listens on +i
BCN_NODE = f"127.0.0.1:{BCN_RPC_PORT}"


def bcn_node(method, params=None):
    return json_rpc(f"http://{BCN_NODE}", method, params, 30)


def bcn_mine(address: str, num_blocks: int) -> None:
    subprocess.run(
        [
            os.path.join(BCN_BINDIR, "minerd"),
            "--wallet-address=" + address,
            "--bytecoind-address=" + BCN_NODE,
            f"--limit={num_blocks}",
        ],
        capture_output=True,
        timeout=600,
    )


def bcn_height() -> int:
    return bcn_node("get_status")["top_block_height"]


class Test(BaseTest):
    __test__ = True
    test_coin = Coins.BCN
    start_ltc_nodes = False
    start_xmr_nodes = False
    bcn_procs = []
    bcn_void_addr = None
    bcn_mining_thread = None
    extra_wait_time = 0
    max_fee: int = 10000

    @classmethod
    def prepareExtraDataDir(cls, i):
        if i != 0:
            return  # one bytecoind for all clients
        node_dir = os.path.join(TEST_DIR, "bcn_node")
        os.makedirs(node_dir, exist_ok=True)
        log = open(os.path.join(node_dir, "bytecoind.log"), "w")
        p = subprocess.Popen(
            [
                os.path.join(BCN_BINDIR, "bytecoind"),
                "--net=test",
                "--data-folder=" + node_dir,
                f"--bytecoind-bind-address={BCN_NODE}",
                f"--p2p-bind-address=127.0.0.1:{BCN_P2P_PORT}",
                "--p2p-external-port=0",
            ],
            stdout=log,
            stderr=subprocess.STDOUT,
            stdin=subprocess.DEVNULL,
        )
        cls.bcn_procs.append(p)
        logging.info("Started bytecoind %d", p.pid)
        for _ in range(60):
            try:
                bcn_node("get_status")
                return
            except Exception:
                time.sleep(1)
        raise ValueError("bytecoind did not start")

    @classmethod
    def addCoinSettings(cls, settings, datadir, node_id):
        settings["chainclients"]["bytecoin"] = {
            "connection_type": "rpc",
            "manage_daemon": False,
            "rpcport": BCN_RPC_PORT,
            "walletrpcport": BCN_WALLET_BASE_PORT + node_id,
            # Required for xmr_based_coins; walletd binds to 127.0.0.1 without HTTP auth
            "walletrpcuser": "",
            "walletrpcpassword": "",
            "datadir": os.path.join(datadir, "bcn_" + str(node_id)),
            "bindir": BCN_BINDIR,
            "blocks_confirmed": 2,
            "anonymity": 3,
            "walletrpctimeout": 300,
        }

    @classmethod
    def prepareExtraCoins(cls):
        # Main wallets from the BasicSwap seeds (Particl mnemonics), then mine to them.
        for sc in cls.swap_clients:
            sc.initialiseWallet(Coins.BCN, raise_errors=True)
        ci0 = cls.swap_clients[0].ci(Coins.BCN)
        cls.bcn_void_addr = ci0.getAddressFromKeys(
            ci0.getNewRandomKey(), ci0.getNewRandomKey()
        )
        for i in (0, 1):
            addr = cls.swap_clients[i].ci(Coins.BCN).getMainWalletAddress()
            logging.info("Mining 25 BCN blocks to client %d %s", i, addr)
            bcn_mine(addr, 25)
        bcn_mine(cls.bcn_void_addr, 12)  # unlock the coinbase outputs
        logging.info("BCN blocks: %d", bcn_height() + 1)
        for i in (0, 1):
            ci = cls.swap_clients[i].ci(Coins.BCN)
            for _ in range(120):
                try:
                    if ci.getBalances()[0] >= 200 * ci.COIN():
                        break
                except Exception:
                    pass
                time.sleep(1)
            logging.info(
                "BCN client %d balance %s", i, ci.format_amount(ci.getBalances()[0])
            )

        # BCN blocks come from their own thread: minerd takes a few seconds per
        # call and would slow down the Bitcoin blocks of coins_loop, which the
        # refund tests count (sequence locks of 20 blocks).
        cls.bcn_mining_thread = threading.Thread(target=cls.bcn_mining_loop)
        cls.bcn_mining_thread.start()

    @classmethod
    def bcn_mining_loop(cls):
        while not test_delay_event.is_set():
            if not pause_event.wait(1):
                continue
            try:
                bcn_mine(cls.bcn_void_addr, 1)
            except Exception as e:
                logging.warning(f"BCN mining: {e}")
            test_delay_event.wait(1.0)

    @classmethod
    def tearDownClass(cls):
        logging.info("Finalising Bytecoin test")
        super().tearDownClass()  # sets test_delay_event
        if cls.bcn_mining_thread is not None:
            cls.bcn_mining_thread.join()
            cls.bcn_mining_thread = None
        for p in cls.bcn_procs:
            p.terminate()
            try:
                p.wait(30)
            except subprocess.TimeoutExpired:
                p.kill()
        cls.bcn_procs.clear()

    def test_01_ads_btc_bcn(self):
        run_test_ads_success_path(self, Coins.BTC, self.test_coin)

    def test_02_ads_bcn_btc(self):
        # Reverse bid: the BCN holder makes the offer
        run_test_ads_success_path(self, self.test_coin, Coins.BTC)

    # Both-refund: 32 Bitcoin blocks (the helper's default), not 20 as for WOW.
    # With 20 the coin a lock refund can confirm before the BCN lock is seen
    # (BCN blocks come every ~2 s here), and the "Scriptless coin locked" state is skipped.
    def test_03_ads_btc_bcn_both_refund(self):
        run_test_ads_both_refund(self, Coins.BTC, self.test_coin, lock_value=32)

    def test_04_ads_bcn_btc_both_refund(self):
        run_test_ads_both_refund(self, self.test_coin, Coins.BTC, lock_value=32)

    def market_price_swap(self, partial: bool):
        # BCN sold for BTC at the Nov 2026 market price: 6.8e-10 BTC per BCN, i.e. below one
        # satoshi. The offer's integer rate is 0.
        sc = self.swap_clients
        ci_bcn = sc[0].ci(Coins.BCN)
        amount = (5_000_000 if partial else 2_500_000) * ci_bcn.COIN()
        amount_to = 340_000 if partial else 170_000  # satoshi; a half stays above BTC's minimum
        bid_amount = amount // 2 if partial else amount
        offer_id = sc[0].postOffer(
            Coins.BCN, Coins.BTC, amount, 0, bid_amount, SwapTypes.XMR_SWAP,
            extra_options={"amount_to": amount_to, "amount_negotiable": partial},
        )
        wait_for_offer(test_delay_event, sc[1], offer_id)
        offer = sc[1].getOffer(offer_id)
        assert offer.rate == 0 and offer.amount_to == amount_to
        bid_id = sc[1].postXmrBid(offer_id, bid_amount)
        bid = sc[1].getBid(bid_id)
        # BCN -> BTC is a reverse bid: the bidder's record keeps the two amounts the other way round
        expect_to = bid_amount * amount_to // amount
        assert sorted([bid.amount, bid.amount_to]) == sorted([bid_amount, expect_to]), (bid.amount, bid.amount_to)
        wait_for_bid(test_delay_event, sc[0], bid_id, BidStates.BID_RECEIVED)
        sc[0].acceptBid(bid_id)
        wait_for_bid(test_delay_event, sc[0], bid_id, BidStates.SWAP_COMPLETED, wait_for=300)
        wait_for_bid(test_delay_event, sc[1], bid_id, BidStates.SWAP_COMPLETED, sent=True, wait_for=60)

    def test_07_ads_bcn_btc_market_price(self):
        # rate below 1 satoshi per BCN: refused before the rate precision patch
        self.market_price_swap(partial=False)

    def test_08_ads_bcn_btc_market_price_partial(self):
        # half of the offer: amount_to in proportion to the offer's amounts
        self.market_price_swap(partial=True)

    def test_05_ads_btc_bcn_swipe_refund(self):
        run_test_ads_swipe_refund(self, Coins.BTC, self.test_coin, lock_value=20)

    def test_06_ads_bcn_btc_swipe_refund(self):
        run_test_ads_swipe_refund(self, self.test_coin, Coins.BTC, lock_value=20)
