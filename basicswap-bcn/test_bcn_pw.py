#!/usr/bin/env python3
"""BCNInterface wallet passwords against an isolated BCN testnet. TEST ONLY.
Set, change, unlock, lock, wrong passwords, encryptIfUnencrypted, swap wallet caches.
usage: test_bcn_pw.py BASICSWAP_REPO NODE_BIN_DIR WALLETD_BIN_DIR WORK_DIR
"""
import logging, os, shutil, subprocess, sys, time

REPO, NBIN, WBIN, W = [os.path.abspath(a) for a in sys.argv[1:5]]
sys.path.insert(0, REPO)
from basicswap.interface.bcn.bcn import BCNInterface  # noqa: E402
from basicswap.interface.bcn.walletd import MAIN, WalletPasswordError  # noqa: E402

logging.basicConfig(level=logging.WARNING, format="%(asctime)s %(levelname)s %(message)s")
MH = [sys.executable, "-I", "/srv/hdd/tests/p2p-escrow/cli/mh.py", NBIN, W + "/net"]
NODE = "127.0.0.1:9081"
ok = True


def mh(*a):
    return subprocess.run(MH + list(a), capture_output=True, text=True).stdout.strip()


def check(cond, what):
    global ok
    print("   [%s] %s" % ("ok" if cond else "FAIL", what), flush=True)
    ok = ok and bool(cond)


def raises_pw(fn):
    try:
        fn()
    except WalletPasswordError:
        return True
    except Exception as e:
        print("      (other error: %s)" % e)
    return False


def mine(n):
    mh("mine", str(n), MADDR, NODE)
    time.sleep(3)


def wait_until(pred, n=60):
    for _ in range(n):
        try:
            if pred():
                return True
        except Exception:
            pass
        time.sleep(2)
    return False


subprocess.run(MH + ["stopall"], capture_output=True)
shutil.rmtree(W, ignore_errors=True)
os.makedirs(W + "/net")
print("=== 0. testnet: node + miner")
print("  ", mh("node-start"))
MADDR = mh("wallet-start", "miner", "9371", NODE)
mine(40)
wait_until(lambda: float(mh("bal", "9371")) > 1500)

settings = {"blocks_confirmed": 2, "rpcport": 9081, "walletrpcport": 0, "bindir": WBIN,
            "datadir": W + "/bcn", "anonymity": 0, "walletrpctimeout": 300}
ci = BCNInterface(settings, "regtest")
try:
    print("=== 1. unencrypted main wallet with a swap lock watcher")
    kv, ks = ci.getNewRandomKey(), ci.getNewRandomKey()
    ci.initialiseWallet(kv, ks, restore_height=ci.getChainHeight() - 1)
    addr = ci.getMainWalletAddress()
    mh("send", "9371", addr, "500")
    mine(12)
    check(wait_until(lambda: ci.getBalances()[0] >= 500 * 10**8), "main wallet funded")
    check(ci.isWalletEncrypted() is False, "isWalletEncrypted: no")
    kbv, kbs = ci.getNewRandomKey(), ci.getNewRandomKey()
    Kbs = ci.getPubkey(kbs)
    rh = ci.getChainHeight() - 1
    amount = 10 * 10**8
    ci.publishBLockTx(kbv, Kbs, amount, 0)
    mine(12)
    check(isinstance(ci.findTxB(kbv, Kbs, amount, 2, rh, False), dict), "lock watcher wallet sees the lock")

    print("=== 2. first password (prepare / Set Password)")
    ci.changeWalletPassword("", "pw1")
    check(ci._wallet_password is None, "wallet left locked after the first password, as XMR")
    check(ci.isWalletEncrypted() is True, "isWalletEncrypted: yes")
    info = ci.getWalletInfo()
    check(info.get("locked") is True and info.get("encrypted") is True, "getWalletInfo while locked: %s" %
          {k: info.get(k) for k in ("locked", "encrypted")})
    check(raises_pw(lambda: ci.getBalances()), "locked: wallet does not open without the password")

    print("=== 3. unlock")
    ci.unlockWallet("pw1", check_seed=False)
    check(ci.getMainWalletAddress() == addr, "unlocked: same main address")
    check(wait_until(lambda: ci.getBalances()[0] >= 480 * 10**8), "unlocked: balance (500 minus the 10 BCN lock and fee)")
    check(isinstance(ci.findTxB(kbv, Kbs, amount, 2, rh, False), dict), "swap wallet cache re-encrypted, opens with pw1")
    info = ci.getWalletInfo()
    check(info.get("locked") is False and info.get("encrypted") is True, "getWalletInfo unlocked: encrypted, not locked")

    print("=== 4. change password")
    ci.changeWalletPassword("pw1", "pw2")
    check(ci.getMainWalletAddress() == addr and ci.getBalances()[0] > 0, "pw1 -> pw2, wallet works")
    check(raises_pw(lambda: ci.changeWalletPassword("bad", "pw3")), "wrong old password refused")
    ci.lockWallet()
    ci.unlockWallet("pw2", check_seed=False)
    check(ci.getBalances()[0] > 0, "still pw2 after the refused change")

    print("=== 5. wrong password on unlock")
    ci.lockWallet()
    ci.unlockWallet("nope", check_seed=False)
    check(raises_pw(lambda: ci.getBalances()), "wrong password: invalid password error")
    ci.lockWallet()
    ci.unlockWallet("pw2", check_seed=False)

    print("=== 6. encryptIfUnencrypted (wallet left without a password)")
    ci.changeWalletPassword("pw2", "")
    ci.unlockWallet("", check_seed=False)
    check(ci.isWalletEncrypted() is False, "password removed")
    ci.unlockWallet("pw3", check_seed=False, encrypt_if_unencrypted=True)
    check(ci.isWalletEncrypted() is True, "unlock with encrypt_if_unencrypted set the password")
    check(ci.getBalances()[0] > 0 and ci.getMainWalletAddress() == addr, "opens with pw3")

    print("=== 7. swap cache with another password is re-created from the keys")
    name = [n for n in ci._pool.names() if n != MAIN][0]
    ci._pool.set_password(name, "pw3", "other")
    found = ci.findTxB(kbv, Kbs, amount, 2, rh, False)
    check(isinstance(found, dict) and found["amount"] == amount, "findTxB after re-creating the cache: %s" % found)

    print("=== 8. lock stops every walletd")
    ci.lockWallet()
    check(len(ci._pool._procs) == 0, "no walletd left running")
finally:
    ci.close()
    subprocess.run(MH + ["stopall"], capture_output=True)
print("=== RESULT:", "ALL OK" if ok else "SOME CHECKS FAILED")
