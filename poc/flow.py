#!/usr/bin/env python3
"""End-to-end escrow trade on the isolated BCN testnet (node 127.0.0.1:9081).
flow.py TRADE_JSON KEYNAME_FOR_PAYOUT PAYOUT_WALLET LABEL
 1. seller (miner wallet here) funds the escrow address
 2. every party watches the escrow with the view-only wallet
 3. two parties combine shares -> full escrow wallet -> sweep to PAYOUT_WALLET
"""
import json, subprocess, sys, time, urllib.request

D = "/srv/hdd/tests/p2p-escrow"
trade_file, payout_key, payout_wallet, label = sys.argv[1:5]
T = json.load(open(trade_file))
AMOUNT = 1000 * 10**8  # 1000 BCN

def sh(cmd): return subprocess.run(["bash", "-c", "cd %s; source ./lib.sh; %s" % (D, cmd)],
                                    capture_output=True, text=True, check=True).stdout.strip()

def rpc(port, method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%d/json_rpc" % port, headers={"Content-Type": "application/json"},
        data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=120).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]

def node_h(): return rpc(9081, "get_status")["top_block_height"]

def start(name, port):
    sh("wallet_run %s %d" % (name, port))
    for _ in range(90):
        try:
            if rpc(port, "get_status")["top_block_height"] == node_h(): return
        except Exception: pass
        time.sleep(1)
    raise RuntimeError("wallet %s did not sync" % name)

def wait_sync(port):
    for _ in range(90):
        if rpc(port, "get_status")["top_block_height"] == node_h(): return
        time.sleep(1)

def addr(port): return rpc(port, "get_addresses")["addresses"][0]
def bal(port): return rpc(port, "get_balance")
def mine(n, a): sh("mine %d %s" % (n, a))
def bcn(x): return "%.8f BCN" % (x / 1e8)

def send(port, src, dst, amount, sweep=False):
    tx = rpc(port, "create_transaction", {
        "transaction": {"transfers": [{"address": dst, "amount": amount}], "anonymity": 0},
        "spend_addresses": [src], "change_address": src, "subtract_fee_from_amount": sweep})
    rpc(port, "send_transaction", {"binary_transaction": tx["binary_transaction"]})
    return tx["transaction"]["hash"], tx["transaction"].get("fee")

print("=== %s" % label)
start("miner", 9171)
maddr = addr(9171)
if bal(9171)["spendable"] < 2 * AMOUNT:
    mine(30, maddr); wait_sync(9171)
print("seller(miner) spendable:", bcn(bal(9171)["spendable"]))

# escrow view-only wallet for this trade
sh("wallet_create escrow_view '%s' >/dev/null" % T["view_only"])
start("escrow_view", 9172)
eaddr = addr(9172)
print("escrow address:", eaddr)

h, fee = send(9171, maddr, eaddr, AMOUNT)
print("1) seller funded escrow, tx", h, "fee", bcn(fee or 0))
mine(6, maddr); wait_sync(9172)
b = bal(9172)
print("2) view-only escrow wallet sees:", bcn(b["spendable"]), "spendable,", bcn(b.get("locked_or_unconfirmed", 0)), "locked")

# two parties combine their shares
sh("wallet_create escrow_full '%s' >/dev/null" % T[payout_key])
start("escrow_full", 9173)
assert addr(9173) == eaddr, "combined key gives a different address!"
print("3) combined key (%s) opens the same address, spendable %s" % (payout_key, bcn(bal(9173)["spendable"])))
sh("wallet_create %s '%s' >/dev/null" % (payout_wallet, T["wallet_" + payout_wallet]))
start(payout_wallet, 9174)
paddr = addr(9174)
h, fee = send(9173, eaddr, paddr, bal(9173)["spendable"], sweep=True)
print("4) escrow swept to %s, tx %s, fee %s" % (payout_wallet, h, bcn(fee or 0)))
mine(6, maddr); wait_sync(9174); wait_sync(9172)
print("5) %s wallet balance: %s; escrow left (view-only): %s" % (
    payout_wallet, bcn(bal(9174)["spendable"] + bal(9174).get("locked_or_unconfirmed", 0)),
    bcn(bal(9172)["spendable"])))
for n in ("escrow_view", "escrow_full", payout_wallet): sh("wallet_stop " + n)
