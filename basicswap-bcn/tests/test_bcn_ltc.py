#!/usr/bin/env python3
# -*- coding: utf-8 -*-

# Bytecoin (BCN) <-> Litecoin (LTC) adaptor-signature swaps in BasicSwap's test harness. bcn-p2p, TEST VERSION.
# Distributed under the MIT software license.
#
# The same setup as test_bcn.py (one isolated BCN --net=test bytecoind, a walletd per client) plus the
# harness's Litecoin regtest nodes. Run only the LTC tests (the class inherits the BTC ones):
#   BCN_BINDIR=/path/to/bin TEST_DIR=/dev/shm/bsxbcnltc \
#     pytest -v -s -k "test_1" tests/basicswap/extended/test_bcn_ltc.py
#
# Waits: the side that finishes second has to wait for the BCN lock to be spendable (10 BCN blocks), which
# with the LTC nodes running takes longer than the stock helpers' 30-40 s. The first run (02.12.2026) timed
# out in 3 of 6 tests although both sides completed seconds later; so: extra_wait_time and a success path
# with a longer second wait.

import random

from basicswap.basicswap import BidStates, Coins, SwapTypes
from tests.basicswap.extended import test_bcn as base
from tests.basicswap.extended.test_dcr import run_test_ads_both_refund, run_test_ads_swipe_refund
from tests.basicswap.test_xmr import test_delay_event
from tests.basicswap.util.common import wait_for_bid, wait_for_offer


def ads_success(self, coin_from: Coins, coin_to: Coins, second_wait: int = 180):
    """run_test_ads_success_path (test_dcr.py) with a longer wait for the second side."""
    sc = self.swap_clients
    ci_from, ci_to = sc[0].ci(coin_from), sc[1].ci(coin_to)
    self.prepare_balance(coin_to, 100.0, 1801, 1800)
    self.prepare_balance(coin_from, 100.0, 1800, 1801)
    amt_swap = ci_from.make_int(random.uniform(0.1, 2.0), r=1)
    rate_swap = ci_to.make_int(random.uniform(0.2, 20.0), r=1)
    offer_id = sc[0].postOffer(coin_from, coin_to, amt_swap, rate_swap, amt_swap, SwapTypes.XMR_SWAP)
    wait_for_offer(test_delay_event, sc[1], offer_id)
    bid_id = sc[1].postXmrBid(offer_id, amt_swap)
    wait_for_bid(test_delay_event, sc[0], bid_id, BidStates.BID_RECEIVED)
    sc[0].acceptBid(bid_id)
    wait_for_bid(test_delay_event, sc[0], bid_id, BidStates.SWAP_COMPLETED, wait_for=300)
    wait_for_bid(test_delay_event, sc[1], bid_id, BidStates.SWAP_COMPLETED, sent=True, wait_for=second_wait)


class TestLTC(base.Test):
    __test__ = True
    start_ltc_nodes = True
    extra_wait_time = 120

    def test_11_ads_ltc_bcn(self):
        ads_success(self, Coins.LTC, self.test_coin)

    def test_12_ads_bcn_ltc(self):
        # reverse bid: the BCN holder makes the offer
        ads_success(self, self.test_coin, Coins.LTC)

    def test_13_ads_ltc_bcn_both_refund(self):
        run_test_ads_both_refund(self, Coins.LTC, self.test_coin, lock_value=32)

    def test_14_ads_bcn_ltc_both_refund(self):
        run_test_ads_both_refund(self, self.test_coin, Coins.LTC, lock_value=32)

    def test_15_ads_ltc_bcn_swipe_refund(self):
        run_test_ads_swipe_refund(self, Coins.LTC, self.test_coin, lock_value=20)

    def test_16_ads_bcn_ltc_swipe_refund(self):
        run_test_ads_swipe_refund(self, self.test_coin, Coins.LTC, lock_value=20)
