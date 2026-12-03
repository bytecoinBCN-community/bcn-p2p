# -*- coding: utf-8 -*-

# Bytecoin (BCN) for BasicSwap. bcn-p2p, TEST VERSION.
# Distributed under the MIT software license.
#
# BCN is a CryptoNote coin without scripts, like Monero: ed25519 keys, an
# address made of a spend key and a view key. So the adaptor-signature swap,
# its key sums and the DLEAG proof are inherited from XMRInterface unchanged.
# What differs is the wallet and the node:
#   - bytecoind JSON-RPC instead of monerod;
#   - walletd (one wallet per process, see walletd.py) instead of
#     monero-wallet-rpc; swap wallets are legacy wallets made from imported keys;
#   - a restore height becomes walletd --creation-timestamp (timestamp of that
#     block minus a day), which needs walletd with the bcn-p2p 0002 patch.

import json
import os
import time

import basicswap.util_xmr as xmr_util
from basicswap.chainparams import Coins
from basicswap.interface.base import CoinInterface
from basicswap.interface.xmr.xmr import XMRInterface
from basicswap.util import (
    b2h,
    ensure,
    ChainNotSyncedError,
    TemporaryError,
)
from basicswap.interface.bcn.chainparams import AMETHYST_PREFIX, BCN_COIN, MAINNET_MIN_CONFIRMATIONS
from basicswap.interface.bcn.walletd import MAIN, WalletdPool, WalletPasswordError, json_rpc

CHAIN_SYNCED_CACHE_SECONDS: int = 30
RESTORE_MARGIN_SECONDS: int = 86400  # block timestamps may be off; walletd also rounds down


class BCNInterface(XMRInterface):
    @staticmethod
    def coin_type():
        return Coins.BCN

    @staticmethod
    def ticker_str() -> int:
        return Coins.BCN.name

    @staticmethod
    def COIN():
        return BCN_COIN

    @staticmethod
    def exp() -> int:
        return 8

    @staticmethod
    def depth_spendable() -> int:
        return 10  # MINED_MONEY_UNLOCK_WINDOW; walletd spends after DEFAULT_CONFIRMATIONS

    @staticmethod
    def est_lock_tx_vsize() -> int:
        return 1200  # 2 inputs with ring 4, 2 outputs; BCN pays per byte

    @staticmethod
    def xmr_swap_b_lock_spend_tx_vsize() -> int:
        return 800

    @staticmethod
    def max_tx_inputs() -> int:
        return 60

    def max_batched_lock_outputs(self) -> int:
        return 15

    def is_transient_error(self, ex) -> bool:
        s = str(ex).lower()
        # network faults too (Windows: "[Errno 11001] getaddrinfo failed", "forcibly closed"; Linux: "name resolution")
        if any(x in s for x in ("not enough", "connection", "timed out", "busy", "did not start", "getaddrinfo",
                                "name resolution", "urlopen error", "forcibly closed", "network is unreachable")):
            return True
        return CoinInterface.is_transient_error(self, ex)

    def __init__(self, coin_settings, network, swap_client=None, **kwargs):
        # Not XMRInterface.__init__: it wires monerod / monero-wallet-rpc.
        CoinInterface.__init__(
            self,
            coin_settings=coin_settings,
            network=network,
            swap_client=swap_client,
            **kwargs,
        )
        # BasicSwap copies only known keys into coin_settings; BCN's own keys are
        # read from the chain client settings (basicswap.json) directly.
        if swap_client is not None and hasattr(swap_client, "getChainClientSettings"):
            extra = swap_client.getChainClientSettings(Coins.BCN) or {}
            coin_settings = {**extra, **coin_settings}
        self._addr_prefix = self.chainparams_network()["address_prefix"]
        self._subaddr_prefix = self.chainparams_network()["subaddress_prefix"]
        self.blocks_confirmed = coin_settings["blocks_confirmed"]
        if network == "mainnet" and self.blocks_confirmed < MAINNET_MIN_CONFIRMATIONS:
            # Few miners: a short reorg could remove a lock that looked confirmed (see README, mainnet)
            self._log_early = f"BCN blocks_confirmed {self.blocks_confirmed} raised to {MAINNET_MIN_CONFIRMATIONS} on mainnet"
            self.blocks_confirmed = MAINNET_MIN_CONFIRMATIONS
        self._restore_height = coin_settings.get("restore_height", 0)
        # Used when there is no restore height: the wallet may be created offline
        self._restore_timestamp = coin_settings.get("restore_timestamp", 0)
        self.setFeePriority(coin_settings.get("fee_priority", 0))
        self._sc = swap_client
        self._log = self._sc.log if self._sc and self._sc.log else __import__("logging")
        self._wallet_password = None
        self._have_checked_seed = False
        self._wallet_filename = MAIN
        self._cached_main_wallet_address = None
        self._chain_synced_until: float = 0
        self._rpctimeout = coin_settings.get("rpctimeout", 60)
        self._walletrpctimeout = coin_settings.get("walletrpctimeout", 120)
        self._anonymity = coin_settings.get("anonymity", 3)
        self._num_chaininfo_retries = coin_settings.get("numchaininforetries", 20)
        self._chaininfo_retry_delay = coin_settings.get("chaininforetrydelay", 1)

        rpchost = coin_settings.get("rpchost", "127.0.0.1")
        # rpchost may be a URL of a remote node, e.g. https://node.bytecoin.community (rpcport 443):
        # walletd takes it as --bytecoind-remote-address and the RPC goes over HTTPS
        self._node = "%s:%d" % (rpchost, coin_settings["rpcport"])
        self._node_url = self._node if "://" in rpchost else "http://" + self._node
        datadir = coin_settings.get("datadir", os.path.expanduser("~/.basicswap/bcn"))
        self._datadir = datadir
        self._pool = WalletdPool(
            bindir=coin_settings.get("bindir", ""),
            datadir=datadir,
            net="main" if network == "mainnet" else "test",
            node=self._node,
            log=self._log,
            main_port=coin_settings.get("walletrpcport", 0),
            max_swap_wallets=coin_settings.get("max_swap_wallets", 3),
        )
        self._sent_locks_file = os.path.join(datadir, "sent_lock_txs.json")
        if getattr(self, "_log_early", None):
            self._log.warning(self._log_early)

    # ------------------------------------------------------------------ node
    def _rpc_node(self, method, params=None, timeout=None):
        return json_rpc(self._node_url, method, params, timeout or self._rpctimeout)

    # For the UI's RPC page (variant 0/1: bytecoind, 2: main walletd)
    def rpc(self, method, params=None):
        return self._rpc_node(method, params or None)

    def rpc2(self, method, params=None):
        return self._rpc_node(method, params or None)

    def rpc_wallet(self, method, params=None):
        with self._mx_wallet:
            return self._w(MAIN, method, params or None)

    def _pw(self) -> str:
        return self._wallet_password or ""

    def _w(self, name, method, params=None, timeout=None):
        return self._pool.rpc(name, self._pw(), method, params, timeout or self._walletrpctimeout)

    def _creation_ts(self, restore_height: int) -> int:
        if not restore_height or restore_height <= 0:
            return 0
        try:
            hdr = self._rpc_node("get_block_header", {"height_or_depth": int(restore_height)})
            return max(0, hdr["block_header"]["timestamp"] - RESTORE_MARGIN_SECONDS)
        except Exception as e:
            self._log.warning(f"BCN restore height {restore_height} not found ({e}), scanning from genesis")
            return 0

    def _import_line(self, kbv: bytes, Kbs: bytes, kbs: bytes = None) -> str:
        # walletd legacy import: spend_pub, view_pub, spend_secret, view_secret; secrets little endian
        Kbv = self.getPubkey(kbv)
        spend_sec = b2h(kbs[::-1]) if kbs is not None else "0" * 64
        return b2h(Kbs) + b2h(Kbv) + spend_sec + b2h(kbv[::-1])

    def _open_swap_wallet(self, name: str, import_line: str, restore_height: int):
        if self._pool.exists(name):
            try:
                self._pool.url(name, self._pw())
            except WalletPasswordError:
                # A cache left with another password: re-create it from the keys
                self._log.warning(f"BCN swap wallet {name[:12]}... has another password, re-creating it")
                self._pool.remove(name)
        if not self._pool.exists(name):
            self._pool.create(name, import_line, self._creation_ts(restore_height), self._pw())
        top = self._rpc_node("get_status")["top_block_height"]
        if not self._pool.wait_synced(name, self._pw(), top, timeout=self._walletrpctimeout):
            raise TemporaryError(f"BCN wallet {name[:12]}... is syncing")

    def testDaemonRPC(self, with_wallet=True) -> None:
        self._rpc_node("get_status")

    def getDaemonVersion(self):
        if self._core_version is None:
            self._core_version = 3050100  # bytecoind 3.5.1 does not report a version over RPC
        return self._core_version

    def getChainHeight(self, full_output: bool = False):
        # Monero "height" = number of blocks; BCN top_block_height = index of the top block.
        for i in range(self._num_chaininfo_retries):
            try:
                st = self._rpc_node("get_status")
                h = st["top_block_height"] + 1
                return {"height": h, "untrusted": False} if full_output else h
            except Exception as e:
                if i < self._num_chaininfo_retries - 1 and self.is_transient_error(e):
                    time.sleep(self._chaininfo_retry_delay)
                    continue
                raise

    def getBlockchainInfo(self):
        st = self._rpc_node("get_status")
        top, known = st["top_block_height"], max(st["top_known_block_height"], st["top_block_height"])
        return {
            "blocks": top + 1,
            "known_block_count": known + 1,
            "verificationprogress": (top + 1) / (known + 1),
        }

    def isChainSynced(self) -> bool:
        if time.monotonic() < self._chain_synced_until:
            return True
        st = self._rpc_node("get_status")
        if st["top_known_block_height"] > st["top_block_height"] + 1:
            return False
        if self._pool.exists(MAIN):
            wh = self._w(MAIN, "get_status")["top_block_height"]
            if wh + 2 < st["top_block_height"]:
                return False
        self._chain_synced_until = time.monotonic() + CHAIN_SYNCED_CACHE_SECONDS
        return True

    def get_fee_rate(self, conf_target: int = 2):
        fpb = self._rpc_node("get_status")["recommended_fee_per_byte"]
        return float(self.format_amount(fpb * 1000)), "get_status"

    def getSendFeeEstimate(self):
        fpb = self._rpc_node("get_status")["recommended_fee_per_byte"]
        return fpb, fpb, 0

    def getRedeemFeeRate(self) -> int:
        return self.getSendFeeEstimate()[0] * 1000

    def publishTx(self, tx: bytes) -> None:
        self._rpc_node("send_transaction", {"binary_transaction": tx.hex()})

    def isTxDoubleSpendError(self, err_str: str) -> bool:
        return "spent" in err_str.lower() or "-103" in err_str

    def getTransaction(self, txid: bytes):
        try:
            rv = self._rpc_node("get_raw_transaction", {"hash": txid.hex()})
        except ValueError as e:
            if "-5" in str(e):  # HASH_NOT_FOUND
                return {"missed_tx": [txid.hex()], "txs": []}
            raise
        tx = rv["transaction"]
        in_pool = int(tx.get("block_hash", "0") or "0", 16) == 0
        return {"txs": [{"in_pool": in_pool, "block_height": tx.get("block_height", 0)}]}

    def getTxDepthAndHeight(self, txid: bytes):
        rv = self.getTransaction(txid)
        if txid.hex() in rv.get("missed_tx", []):
            return None, None
        tx = rv["txs"][0]
        if tx["in_pool"]:
            return 0, None
        return self.getChainHeight() - tx["block_height"], tx["block_height"]

    # ---------------------------------------------------------- main wallet
    def createWallet(self, params):
        raise NotImplementedError("BCN wallets are created by initialiseWallet / swap methods")

    def openWallet(self, filename):
        self._pool.url(filename, self._pw())

    def initialiseWallet(self, key_view: bytes, key_spend: bytes, restore_height=None) -> None:
        with self._mx_wallet:
            if not self._pool.exists(MAIN):
                line = self._import_line(key_view, self.getPubkey(key_spend), key_spend)
                rh = self._restore_height if restore_height is None else restore_height
                ts = self._creation_ts(rh) if rh else self._restore_timestamp
                self._pool.create(MAIN, line, ts, self._pw())
            self.openWallet(MAIN)

    def ensureWalletExists(self) -> None:
        with self._mx_wallet:
            self.openWallet(MAIN)

    def _balance(self, name: str):
        b = self._w(name, "get_balance")
        unlocked = b["spendable"] + b.get("spendable_dust", 0)
        return unlocked, unlocked + b["locked_or_unconfirmed"]

    def getWalletInfo(self):
        with self._mx_wallet:
            try:
                self.openWallet(MAIN)
            except (FileNotFoundError, WalletPasswordError) as e:
                return {"no_data": True, "name": self.coin_name(),
                        "encrypted": isinstance(e, WalletPasswordError),
                        "locked": True, "balance": 0, "unconfirmed_balance": 0}
            unlocked, total = self._balance(MAIN)
            rv = {
                "wallet_blocks": self._w(MAIN, "get_status")["top_block_height"] + 1,
                "balance": self.format_amount(unlocked),
                "unconfirmed_balance": self.format_amount(total - unlocked),
                "encrypted": bool(self._wallet_password),
                "locked": False,
            }
        try:
            rv["max_lock_amount"] = self.format_amount(self.estMaxLockAmount(1))
        except Exception as e:
            self._log.debug(f"BCN max lock amount unavailable: {e}")
        return rv

    def _main_addr(self) -> str:
        # Caller holds _mx_wallet (a plain Lock, not reentrant).
        if self._cached_main_wallet_address is None:
            self._cached_main_wallet_address = self._w(MAIN, "get_addresses")["addresses"][0]
        return self._cached_main_wallet_address

    def getMainWalletAddress(self) -> str:
        with self._mx_wallet:
            return self._main_addr()

    def getNewAddress(self, placeholder) -> str:
        # Legacy BCN wallets have no subaddresses; extra random addresses would not
        # be recoverable from the BasicSwap seed, so the main address is reused.
        return self.getMainWalletAddress()

    def isValidAddress(self, address: str) -> bool:
        # Legacy ("2...", swap wallets) and, on mainnet, Amethyst ("bcnZ...", BCN Wallet): a user may
        # withdraw to either. Both carry two curve points after the prefix; walletd sends to both.
        prefixes = [self._addr_prefix] + ([AMETHYST_PREFIX] if self._network == "mainnet" else [])
        err = None
        for prefix in prefixes:
            try:
                P1, P2 = xmr_util.decode_address(address, prefix)
                ensure(self.verifyPubkey(P1), "Invalid spend key")
                ensure(self.verifyPubkey(P2), "Invalid view key")
                return True
            except Exception as e:
                err = e
        self._log.warning(f"Invalid BCN address: {err}")
        return False

    def isAddressMine(self, address: str) -> bool:
        try:
            return address == self.getMainWalletAddress()
        except Exception:
            return False

    def getBalances(self):
        with self._mx_wallet:
            if not self.isChainSynced():
                raise TemporaryError("BCN wallet is syncing")
            return self._balance(MAIN)

    def _create_tx(self, name, transfers, spend_address, subtract_fee=False, unlock=0):
        return self._w(name, "create_transaction", {
            "transaction": {"transfers": transfers, "anonymity": self._anonymity,
                            "unlock_block_or_timestamp": unlock},
            "spend_addresses": [spend_address],
            "change_address": spend_address,
            "subtract_fee_from_amount": subtract_fee,
        })

    def estLockTxsFee(self, amount: int, num_locks: int) -> int:
        with self._mx_wallet:
            src = self._main_addr()
            rv = self._create_tx(MAIN, [{"address": src, "amount": amount // num_locks}] * num_locks, src)
            return rv["transaction"]["fee"]

    def estMaxLockAmount(self, num_locks: int) -> int:
        with self._mx_wallet:
            unlocked, _ = self._balance(MAIN)
            if unlocked <= 0:
                return 0
            src = self._main_addr()
            rv = self._create_tx(MAIN, [{"address": src, "amount": unlocked}], src, subtract_fee=True)
            fee = rv["transaction"]["fee"]
            return max(0, unlocked - fee * num_locks)

    # ------------------------------------------------------------- coin B lock
    def _sent_locks(self) -> dict:
        try:
            with open(self._sent_locks_file) as f:
                return json.load(f)
        except (OSError, ValueError):
            return {}

    def _remember_lock(self, addresses, txid: str):
        d = self._sent_locks()
        for a in addresses:
            d[a] = txid
        tmp = self._sent_locks_file + ".tmp"
        with open(tmp, "w") as f:
            json.dump(d, f)
        os.replace(tmp, self._sent_locks_file)

    def findPendingLockTx(self, lock_addrs):
        """walletd has no list of in-flight outgoing txs, so sent lock txids are
        remembered in a file; a lock is pending while the node still knows its tx."""
        lock_addrs = set(lock_addrs)
        by_tx = {}
        for a, txid in self._sent_locks().items():
            if a in lock_addrs:
                by_tx.setdefault(txid, set()).add(a)
        for txid, paid in by_tx.items():
            if self.getTxDepth(bytes.fromhex(txid)) is not None:
                self._log.warning(f"Already sending to {len(paid)} of {len(lock_addrs)} lock address(es) in tx: {txid}")
                return bytes.fromhex(txid), paid
        return None

    def publishBLockTx(self, kbv, Kbs, output_amount, feerate, unlock_time=0) -> bytes:
        return self.publishBLockTxs([(kbv, Kbs, output_amount)], feerate, unlock_time)[0]

    def publishBLockTxs(self, locks, feerate: int = 0, unlock_time: int = 0):
        with self._mx_wallet:
            dests = [{"amount": amt, "address": xmr_util.encode_address(self.getPubkey(kbv), Kbs, self._addr_prefix)}
                     for kbv, Kbs, amt in locks]
            in_flight = self.findPendingLockTx({d["address"] for d in dests})
            if in_flight is not None:
                tx_hash, paid = in_flight
                return tx_hash, [n for n, d in enumerate(dests) if d["address"] in paid]
            src = self._main_addr()
            rv = self._create_tx(MAIN, dests, src, unlock=unlock_time)
            txid = rv["transaction"]["hash"]
            self._remember_lock([d["address"] for d in dests], txid)
            self._w(MAIN, "send_transaction", {"binary_transaction": rv["binary_transaction"]})
            self._log.info(f"publishBLockTxs {txid} to {len(dests)} BCN lock address(es)")
            return bytes.fromhex(txid), list(range(len(dests)))

    def findTxB(self, kbv, Kbs, cb_swap_value, cb_block_confirmed, restore_height, bid_sender, check_amount=True):
        with self._mx_wallet:
            address = xmr_util.encode_address(self.getPubkey(kbv), Kbs, self._addr_prefix)
            self._open_swap_wallet(address, self._import_line(kbv, Kbs), restore_height)
            got = self._w(address, "get_addresses")["addresses"][0]
            if got != address:
                raise TemporaryError(f"findTxB wallet address {got} does not match swap shared address {address}")
            rv = None
            blocks = self._w(address, "get_transfers", {"address": address, "from_height": 0})["blocks"]
            for blk in blocks:
                for tx in blk.get("transactions", []):
                    amount = sum(t["amount"] for t in tx.get("transfers", [])
                                 if t.get("address") == address and t["amount"] > 0)
                    if amount <= 0:
                        continue
                    if tx.get("unlock_block_or_timestamp", 0) != 0:
                        self._log.warning(f"Coin b lock txn is locked: {tx['hash']}")
                        rv = -1
                        continue
                    if amount == cb_swap_value or check_amount is False:
                        return {"txid": tx["hash"], "amount": amount, "height": tx.get("block_height", 0)}
                    self._log.warning(f"Incorrect amount detected for coin b lock txn: {tx['hash']}")
                    rv = -1
            if rv is None and not self.isChainSynced():
                raise ChainNotSyncedError("findTxB: chain/wallet not fully synced")
            return rv

    def createBLockSpendTx(self, chain_b_lock_txid, address_to, kbv, kbs, cb_swap_value, b_fee_rate,
                           restore_height, spend_actual_balance=False, lock_tx_vout=None):
        with self._mx_wallet:
            Kbs = self.getPubkey(kbs)
            address = xmr_util.encode_address(self.getPubkey(kbv), Kbs, self._addr_prefix)
            name = address + "_spend"
            self._open_swap_wallet(name, self._import_line(kbv, Kbs, kbs), restore_height)
            got = self._w(name, "get_addresses")["addresses"][0]
            if got != address:
                raise TemporaryError(f"spendBLockTx wallet address {got} does not match swap shared address {address}")
            unlocked, total = self._balance(name)
            if total < cb_swap_value:
                self._log.warning("Balance is too low, checking for existing spend.")
                for blk in self._w(name, "get_transfers", {"address": address, "from_height": 0})["blocks"]:
                    for tx in blk.get("transactions", []):
                        if any(t.get("address") == address and t["amount"] < 0 for t in tx.get("transfers", [])):
                            self._log.warning(f"spendBLockTx detected spending tx: {tx['hash']}.")
                            return bytes.fromhex(tx["hash"]), None
                if not spend_actual_balance:
                    raise TemporaryError("Invalid balance")
            if spend_actual_balance and total != cb_swap_value:
                self._log.warning(f"Spending actual balance {total}, not swap value {cb_swap_value}.")
                cb_swap_value = total
            if unlocked < cb_swap_value:
                raise TemporaryError("Invalid unlocked_balance")
            rv = self._create_tx(name, [{"address": address_to, "amount": unlocked}], address, subtract_fee=True)
            return bytes.fromhex(rv["transaction"]["hash"]), bytes.fromhex(rv["binary_transaction"])

    def withdrawCoin(self, value, addr_to: str, sweepall: bool, estimate_fee: bool = False):
        with self._mx_wallet:
            src = self._main_addr()
            if sweepall:
                unlocked, total = self._balance(MAIN)
                if unlocked != total:
                    raise ValueError("Balance must be fully confirmed to use sweep all.")
                sent = unlocked
                rv = self._create_tx(MAIN, [{"address": addr_to, "amount": unlocked}], src, subtract_fee=True)
            else:
                sent = self.make_int(value)
                rv = self._create_tx(MAIN, [{"address": addr_to, "amount": sent}], src)
            tx = rv["transaction"]
            if estimate_fee:
                # tx["amount"] sums all outputs, change included
                if sweepall:
                    sent -= tx["fee"]
                return {"num_txns": 1, "sum_amount": sent, "sum_fee": tx["fee"],
                        "sum_weight": tx.get("size", 0)}
            self._w(MAIN, "send_transaction", {"binary_transaction": rv["binary_transaction"]})
            return tx["hash"]

    def _transfers(self, name, address=""):
        # Fields as in monero-wallet-rpc get_transfers (the UI reads those):
        # positive amount, type in/out, confirmations.
        top = self._w(name, "get_status")["top_block_height"]
        out = []
        for blk in self._w(name, "get_transfers", {"address": address, "from_height": 0})["blocks"]:
            for tx in blk.get("transactions", []):
                amt = sum(t["amount"] for t in tx.get("transfers", []) if t.get("ours", True))
                height = tx.get("block_height", 0)
                out.append({"txid": tx["hash"], "amount": abs(amt), "fee": tx.get("fee", 0),
                            "height": height, "timestamp": tx.get("timestamp", 0),
                            "confirmations": max(0, top - height + 1) if height else 0,
                            "type": "in" if amt >= 0 else "out"})
        return out

    def showLockTransfers(self, kbv, Kbs, restore_height):
        with self._mx_wallet:
            try:
                address = xmr_util.encode_address(self.getPubkey(kbv), Kbs, self._addr_prefix)
                name = address + "_spend" if self._pool.exists(address + "_spend") else address
                if not self._pool.exists(name):
                    self._open_swap_wallet(address, self._import_line(kbv, Kbs), restore_height)
                return {"filename": name, "transfers": self._transfers(name, address)}
            except Exception as e:
                return {"error": str(e)}

    def listWalletTransactions(self, count=100, skip=0, include_watchonly=True):
        try:
            with self._mx_wallet:
                txs = sorted(self._transfers(MAIN), key=lambda x: x["timestamp"], reverse=True)
                return txs[skip: skip + count] if count else txs[skip:]
        except Exception as e:
            self._log.error(f"listWalletTransactions failed: {e}")
            return []

    def findUnusedSwapWalletCaches(self, max_age_days: int):
        wallets_dir = os.path.join(self._datadir, "wallets")
        cutoff = time.time() - max_age_days * 86400
        rv = []
        for e in os.scandir(wallets_dir):
            if not e.name.endswith(".wallet") or e.name == MAIN + ".wallet":
                continue
            st = e.stat()
            if st.st_mtime <= cutoff:
                rv.append((e.path, st.st_size))
        return rv

    def pruneSwapWalletCaches(self, max_age_days: int):
        n = b = 0
        with self._mx_wallet:
            for path, size in self.findUnusedSwapWalletCaches(max_age_days):
                self._pool.stop(os.path.basename(path)[: -len(".wallet")])
                try:
                    os.remove(path)
                except OSError as e:
                    self._log.warning(f"Could not remove {path}: {e}")
                    continue
                n, b = n + 1, b + size
        return n, b

    # ------------------------------------------------------------- passwords
    # Every wallet file (main and swap caches) uses the BasicSwap password.
    # walletd re-encrypts a file only offline (--set-password), so its process is stopped first.
    def _set_password_all(self, old_password: str, new_password: str) -> None:
        self._pool.stop_all()
        self._pool.set_password(MAIN, old_password, new_password)  # raises on a wrong password
        for name in self._pool.names():
            if name == MAIN:
                continue
            try:
                self._pool.set_password(name, old_password, new_password)
            except Exception as e:
                # A swap wallet is only a cache, re-created from the swap keys when needed
                self._log.warning(f"BCN swap wallet {name[:12]}...: {e}; removing the cache")
                self._pool.remove(name)

    def changeWalletPassword(self, old_password, new_password, check_seed_if_encrypt=True):
        self._log.info(f"changeWalletPassword - {self.ticker()}")
        with self._mx_wallet:
            self._set_password_all(old_password, new_password)
            self._wallet_password = new_password
            self._cached_main_wallet_address = None
        # Setting the first password leaves the wallet locked, as for XMR
        if old_password == "":
            self.lockWallet()

    def unlockWallet(self, password: str, check_seed: bool = True, encrypt_if_unencrypted: bool = False) -> None:
        self._log.info(f"unlockWallet - {self.ticker()}")
        self._wallet_password = password
        if encrypt_if_unencrypted:
            self.encryptIfUnencrypted(password)
        if check_seed and not self._have_checked_seed and self._sc:
            self._sc.checkWalletSeed(self.coin_type())

    def isWalletEncrypted(self) -> bool:
        # walletd has no RPC for it: an encrypted wallet does not open without its password
        with self._mx_wallet:
            if not self._pool.exists(MAIN):
                return False
            self._pool.stop(MAIN)
            try:
                self._pool.url(MAIN, "")
                return False
            except WalletPasswordError:
                return True

    def lockWallet(self) -> None:
        self._log.info(f"lockWallet - {self.ticker()}")
        with self._mx_wallet:
            self._wallet_password = None
            self._cached_main_wallet_address = None
            self._pool.stop_all()

    def encryptIfUnencrypted(self, password: str) -> None:
        """Particl is encrypted but the BCN wallet may not be (created before encryption,
        or a password change that stopped partway): give it the same password."""
        with self._mx_wallet:
            if not password or not self._pool.exists(MAIN):
                return
            self._pool.stop(MAIN)
            try:
                self._pool.url(MAIN, password)
                return
            except WalletPasswordError:
                pass
            try:
                self._pool.url(MAIN, "")
            except WalletPasswordError:
                raise WalletPasswordError(MAIN)  # neither: a different password
            self._log.warning(f"{self.coin_name()} wallet has no password, setting it.")
            self._set_password_all("", password)
            self._wallet_password = password
            self._cached_main_wallet_address = None

    def close(self):
        self._pool.stop_all()
