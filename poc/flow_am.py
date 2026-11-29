#!/usr/bin/env python3
"""Amethyst escrow trade on the isolated BCN testnet. TEST ONLY.
flow_am.py TRADE_AM.json ENV_KEY_FOR_PAYOUT PAYOUT_NAME LABEL
seller = stock Amethyst wallet (funded by the legacy miner), escrow = Amethyst address
from split keys (patched walletd), payout = stock Amethyst wallet."""
import json, subprocess, sys, time, urllib.request

D = "/srv/hdd/tests/p2p-escrow"
STOCK, PATCHED = "bytecoin:3.5.1-noble", "bytecoin:escrowtest"
trade_file, payout_key, payout_name, label = sys.argv[1:5]
T = json.load(open(trade_file))
AMOUNT = 1000 * 10**8
UID = subprocess.run(["bash", "-c", "echo $(id -u):$(id -g)"], capture_output=True, text=True).stdout.strip()

def run(args, inp=None, check=True):
    r = subprocess.run(args, input=inp, capture_output=True, text=True)
    if check and r.returncode: raise RuntimeError("%s\n%s%s" % (" ".join(args[:8]), r.stdout, r.stderr))
    return (r.stdout + r.stderr).strip()

def rpc(port, method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%d/json_rpc" % port, headers={"Content-Type": "application/json"},
        data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=120).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]

def mnemonic():
    return run(["sudo", "docker", "run", "--rm", "--entrypoint", "walletd", STOCK, "--create-mnemonic"]).splitlines()[-1].strip()

def create(name, img, env=None, mnem=None):
    run(["bash", "-c", "rm -f %s/%s.wallet; mkdir -p %s/wd-%s" % (D, name, D, name)])
    a = ["sudo", "docker", "run", "--rm", "-i", "--network", "host", "--user", UID, "-v", D + ":/data"]
    if env: a += ["-e", "BCN_ESCROW_AMETHYST=" + env]
    a += ["--entrypoint", "walletd", img, "--net=test", "--wallet-file=/data/%s.wallet" % name,
          "--create-wallet", "--data-folder=/data/wd-" + name]
    out = run(a, inp="%s\n\nx\nx\n" % (mnem or mnemonic()), check=False)
    return out.splitlines()[-1]

def start(name, port, img=STOCK, env=None):
    run(["sudo", "docker", "rm", "-f", "p2pt-w-" + name], check=False)
    run(["mkdir", "-p", "%s/wd-%s" % (D, name)])
    a = ["sudo", "docker", "run", "-d", "--name", "p2pt-w-" + name, "--network", "host", "--user", UID, "-v", D + ":/data"]
    if env: a += ["-e", "BCN_ESCROW_AMETHYST=" + env]
    a += ["--entrypoint", "sh", img, "-c",
          "printf 'x\\n\\n' | walletd --net=test --wallet-file=/data/%s.wallet --data-folder=/data/wd-%s "
          "--bytecoind-remote-address=127.0.0.1:9081 --walletd-bind-address=127.0.0.1:%d" % (name, name, port)]
    run(a)
    for _ in range(120):
        try:
            if rpc(port, "get_status")["top_block_height"] == node_h(): return
        except Exception: pass
        time.sleep(1)
    raise RuntimeError("wallet %s did not sync: %s" % (name, run(["sudo", "docker", "logs", "--tail", "5", "p2pt-w-" + name], check=False)))

def stop(name): run(["sudo", "docker", "rm", "-f", "p2pt-w-" + name], check=False)
def node_h(): return rpc(9081, "get_status")["top_block_height"]
def wait_sync(port):
    for _ in range(120):
        if rpc(port, "get_status")["top_block_height"] == node_h(): return
        time.sleep(1)
def addr(port): return rpc(port, "get_addresses")["addresses"][0]
def bal(port): b = rpc(port, "get_balance"); return b["spendable"], b.get("locked_or_unconfirmed", 0)
def mine(n, a): run(["sudo", "docker", "run", "--rm", "--network", "host", "--entrypoint", "minerd", STOCK,
                     "--wallet-address=" + a, "--bytecoind-address=127.0.0.1:9081", "--limit=%d" % n])
def bcn(x): return "%.8f BCN" % (x / 1e8)
def send(port, src, dst, amount, sweep=False, anonymity=0):
    tx = rpc(port, "create_transaction", {
        "transaction": {"transfers": [{"address": dst, "amount": amount}], "anonymity": anonymity},
        "spend_addresses": [src], "change_address": src, "subtract_fee_from_amount": sweep})
    rpc(port, "send_transaction", {"binary_transaction": tx["binary_transaction"]})
    return tx["transaction"]["hash"]

print("=== " + label)
start("miner", 9171); maddr = addr(9171)
if bal(9171)[0] < 3 * AMOUNT: mine(30, maddr); wait_sync(9171)

# seller: ordinary Amethyst wallet funded from the legacy miner
print("seller wallet:", create("seller_am", STOCK))
start("seller_am", 9175); saddr = addr(9175)
send(9171, maddr, saddr, 2 * AMOUNT); mine(12, maddr); wait_sync(9175)
print("0) seller Amethyst address %s... spendable %s" % (saddr[:12], bcn(bal(9175)[0])))

# escrow view-only wallet (no spend secret, only sH from share commitments)
print("escrow view-only:", create("esc_am_view", PATCHED, T["env_view_only"]))
start("esc_am_view", 9172, PATCHED, T["env_view_only"]); eaddr = addr(9172)
print("escrow Amethyst address:", eaddr)

# wrong key check: one party alone opens a different address
for p in "SBA":
    create("esc_am_single", PATCHED, T["env_single_" + p])
    start("esc_am_single", 9176, PATCHED, T["env_single_" + p])
    print("   single party %s alone -> same address? %s" % (p, addr(9176) == eaddr)); stop("esc_am_single")

h = send(9175, saddr, eaddr, AMOUNT)
print("1) seller (Amethyst) funded escrow, tx", h)
mine(6, maddr); wait_sync(9172)
print("2) view-only escrow sees: %s spendable, %s locked" % tuple(map(bcn, bal(9172))))

print("escrow full:", create("esc_am_full", PATCHED, T["env_" + payout_key]))
start("esc_am_full", 9173, PATCHED, T["env_" + payout_key])
assert addr(9173) == eaddr, "combined key gives a different address!"
print("3) combined key (%s) opens the same address, spendable %s" % (payout_key, bcn(bal(9173)[0])))

print("payout wallet:", create(payout_name, STOCK))
start(payout_name, 9174); paddr = addr(9174)
anon = int(sys.argv[5]) if len(sys.argv) > 5 else 0
h = send(9173, eaddr, paddr, bal(9173)[0], sweep=True, anonymity=anon)
print("4) escrow swept to %s (Amethyst, anonymity %d), tx %s" % (payout_name, anon, h))
mine(6, maddr); wait_sync(9174); wait_sync(9172)
print("5) %s balance: %s; escrow seen by view-only now: %s spendable" % (
    payout_name, bcn(sum(bal(9174))), bcn(bal(9172)[0])))
hist = rpc(9172, "get_transfers", {"from_height": 0, "desired_transactions_count": 100})
outs = [t for blk in hist.get("blocks", []) for t in blk.get("transactions", [])]
print("   view-only history: %d transactions, amounts %s" % (len(outs), [bcn(t.get("amount", 0)) for t in outs]))
for n in ("esc_am_view", "esc_am_full", payout_name, "seller_am", "miner"): stop(n)
