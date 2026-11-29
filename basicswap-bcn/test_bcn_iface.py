#!/usr/bin/env python3
"""BCNInterface (BasicSwap) against an isolated BCN testnet on 166. TEST ONLY.
Checks the coin B side of an adaptor-sig swap without the rest of BasicSwap:
main wallet from keys, shared lock address, lock tx, findTxB, spend with the
summed key, double-send guard, DLEAG.
usage: test_bcn_iface.py BASICSWAP_REPO NODE_BIN_DIR WALLETD_BIN_DIR WORK_DIR
"""
import logging, os, shutil, subprocess, sys, time

REPO, NBIN, WBIN, W = [os.path.abspath(a) for a in sys.argv[1:5]]
sys.path.insert(0, REPO)
from basicswap.interface.bcn.bcn import BCNInterface  # noqa: E402

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
HERE = os.path.dirname(os.path.abspath(__file__))
MH = [sys.executable, "-I", "/srv/hdd/tests/p2p-escrow/cli/mh.py", NBIN, W + "/net"]
NODE = "127.0.0.1:9081"
ok = True


def mh(*a):
    return subprocess.run(MH + list(a), capture_output=True, text=True).stdout.strip()


def check(cond, what):
    global ok
    print("   [%s] %s" % ("ok" if cond else "FAIL", what), flush=True)
    ok = ok and bool(cond)


def mine(n):
    mh("mine", str(n), MADDR, NODE)
    time.sleep(3)


def wait_until(pred, what, n=60):
    for _ in range(n):
        try:
            if pred():
                return True
        except Exception as e:  # noqa: F841
            pass
        time.sleep(2)
    print("   timeout:", what)
    return False


subprocess.run(MH + ["stopall"], capture_output=True)
shutil.rmtree(W, ignore_errors=True)
os.makedirs(W + "/net")
print("=== 0. testnet: node + miner")
print("  ", mh("node-start"))
MADDR = mh("wallet-start", "miner", "9371", NODE)
mine(40)
wait_until(lambda: float(mh("bal", "9371")) > 1500, "miner balance")

settings = {"blocks_confirmed": 2, "rpcport": 9081, "walletrpcport": 0, "bindir": WBIN,
            "datadir": W + "/bcn", "anonymity": 0, "walletrpctimeout": 300}
ci = BCNInterface(settings, "regtest")
try:
    print("=== 1. main wallet from keys")
    ci.testDaemonRPC()
    h0 = ci.getChainHeight()
    kv, ks = ci.getNewRandomKey(), ci.getNewRandomKey()
    ci.initialiseWallet(kv, ks, restore_height=h0 - 1)
    addr = ci.getMainWalletAddress()
    check(addr == ci.getAddressFromKeys(kv, ks), "walletd address == BasicSwap encode_address (prefix 6): " + addr[:16] + "...")
    check(ci.isValidAddress(addr) and ci.isValidAddress(MADDR) is False, "isValidAddress: legacy yes, Amethyst no")
    mh("send", "9371", addr, "500")
    mine(12)
    check(wait_until(lambda: ci.getBalances()[0] >= 500 * 10**8, "main balance"), "main wallet funded 500 BCN")

    print("=== 2. shared lock address (key sums, inherited)")
    kbv_a, kbv_b, kbs_a, kbs_b = (ci.getNewRandomKey() for _ in range(4))
    kbv, kbs = ci.sumKeys(kbv_a, kbv_b), ci.sumKeys(kbs_a, kbs_b)
    Kbs = ci.sumPubkeys(ci.getPubkey(kbs_a), ci.getPubkey(kbs_b))
    check(ci.getPubkey(kbs) == Kbs, "sum of secrets matches sum of public keys")
    proof = ci.proveDLEAG(kbs_a)
    check(ci.verifyDLEAG(proof) and len(proof) == ci.lengthDLEAG(), "DLEAG proof (ed25519 <-> secp256k1) verifies")

    print("=== 3. coin B lock")
    rh = ci.getChainHeight() - 1
    amount = 100 * 10**8
    txid = ci.publishBLockTx(kbv, Kbs, amount, 0)
    check(len(txid) == 32, "lock tx sent: " + txid.hex()[:16])
    txid2 = ci.publishBLockTx(kbv, Kbs, amount, 0)
    check(txid2 == txid, "second publishBLockTx returns the in-flight lock, no double send")
    check(ci.getTxDepth(txid) == 0, "lock tx in mempool (depth 0)")
    mine(12)
    found = ci.findTxB(kbv, Kbs, amount, 2, rh, False)
    check(isinstance(found, dict) and found["amount"] == amount and found["txid"] == txid.hex(),
          "findTxB (view-only legacy wallet, creation time from restore height) sees the lock: %s" % found)
    check(ci.findTxB(kbv, Kbs, amount + 1, 2, rh, False) == -1, "findTxB flags a wrong amount (-1)")
    d = ci.getTxDepth(txid)
    check(d is not None and d >= 10, "lock tx depth %s" % d)

    print("=== 4. spend the lock with the summed key")
    bal0 = ci.getBalances()[1]
    spend_id, blob = ci.createBLockSpendTx(txid, addr, kbv, kbs, amount, 0, rh)
    check(blob is not None and len(blob) > 100, "spend tx built, not relayed (%d bytes)" % len(blob))
    ci.publishTx(blob)
    mine(12)
    check(wait_until(lambda: ci.getBalances()[1] > bal0 + amount - 10**8, "spent coins back"),
          "main wallet got the lock back minus fee (%s -> %s)" % (bal0, ci.getBalances()[1]))
    again_id, again_blob = ci.createBLockSpendTx(txid, addr, kbv, kbs, amount, 0, rh)
    check(again_blob is None and again_id == spend_id, "second spend finds the existing spend tx")

    print("=== 5. wallet helpers")
    est = ci.withdrawCoin(1.5, MADDR, False, estimate_fee=True)
    check(est["sum_fee"] > 0, "withdraw fee estimate %s" % est)
    check(ci.estMaxLockAmount(1) > 0, "estMaxLockAmount %s" % ci.estMaxLockAmount(1))
    info = ci.getWalletInfo()
    check("balance" in info, "getWalletInfo %s" % {k: info[k] for k in ("balance", "wallet_blocks") if k in info})
finally:
    ci.close()
    subprocess.run(MH + ["stopall"], capture_output=True)
print("=== RESULT:", "ALL OK" if ok else "SOME CHECKS FAILED")
