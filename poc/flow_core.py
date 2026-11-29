#!/usr/bin/env python3
"""End-to-end bcn-p2p escrow with the real core (walletd --wallet-type=escrow + bcn-escrow tool).
Isolated testnet node on 127.0.0.1:9081 (lib.sh node_start). TEST ONLY.
Parties: S seller, B buyer, A arbitrator. Release path: S gives its shares to B."""
import json, os, subprocess, sys, time, urllib.request

D = "/srv/hdd/tests/p2p-escrow"
STOCK, CORE = "bytecoin:3.5.1-noble", "bytecoin:escrow-core"
AMOUNT = 1000 * 10**8
ANON = int(sys.argv[1]) if len(sys.argv) > 1 else 3
UID = subprocess.run(["bash", "-c", "echo $(id -u):$(id -g)"], capture_output=True, text=True).stdout.strip()
ok_all = True

def check(cond, what):
    global ok_all
    print("   [%s] %s" % ("ok" if cond else "FAIL", what))
    ok_all &= bool(cond)

def run(args, inp=None, check_rc=True):
    r = subprocess.run(args, input=inp, capture_output=True, text=True)
    if check_rc and r.returncode: raise RuntimeError("%s\n%s%s" % (" ".join(args[:10]), r.stdout, r.stderr))
    return (r.stdout + r.stderr).strip()

def esc(*args):  # bcn-escrow tool
    out = run(["sudo", "docker", "run", "--rm", "--entrypoint", "bcn-escrow", CORE] + list(args), check_rc=False)
    return json.loads(out.splitlines()[-1])

def rpc(port, method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%d/json_rpc" % port, headers={"Content-Type": "application/json"},
        data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=120).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]

def node_h(): return rpc(9081, "get_status")["top_block_height"]

def create(name, img, line, wtype):
    run(["bash", "-c", "rm -f %s/%s.wallet; mkdir -p %s/wd-%s" % (D, name, D, name)])
    a = ["sudo", "docker", "run", "--rm", "-i", "--network", "host", "--user", UID, "-v", D + ":/data",
         "--entrypoint", "walletd", img, "--net=test", "--wallet-file=/data/%s.wallet" % name, "--create-wallet",
         "--data-folder=/data/wd-" + name]
    if wtype == "escrow":
        a += ["--wallet-type=escrow", "--import-keys"]; inp = "%s\nx\nx\n" % line
    elif wtype == "legacy":
        a += ["--wallet-type=legacy", "--import-keys"]; inp = "%s\nx\nx\n" % line
    else:
        inp = "%s\n\nx\nx\n" % line
    return run(a, inp=inp, check_rc=False).splitlines()[-1]

def start(name, port, img):
    run(["sudo", "docker", "rm", "-f", "p2pt-w-" + name], check_rc=False)
    run(["mkdir", "-p", "%s/wd-%s" % (D, name)])
    run(["sudo", "docker", "run", "-d", "--name", "p2pt-w-" + name, "--network", "host", "--user", UID,
         "-v", D + ":/data", "--entrypoint", "sh", img, "-c",
         "printf 'x\\n\\n' | walletd --net=test --wallet-file=/data/%s.wallet --data-folder=/data/wd-%s "
         "--bytecoind-remote-address=127.0.0.1:9081 --walletd-bind-address=127.0.0.1:%d" % (name, name, port)])
    for _ in range(150):
        try:
            if rpc(port, "get_status")["top_block_height"] == node_h(): return
        except Exception: pass
        time.sleep(1)
    raise RuntimeError("wallet %s did not start: %s" % (name, run(["sudo", "docker", "logs", "--tail", "5", "p2pt-w-" + name], check_rc=False)))

def stop(name): run(["sudo", "docker", "rm", "-f", "p2pt-w-" + name], check_rc=False)
def wait_sync(port):
    for _ in range(150):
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
def mnemonic():
    return run(["sudo", "docker", "run", "--rm", "--entrypoint", "walletd", STOCK, "--create-mnemonic"]).splitlines()[-1].strip()

print("=== 1. keys and shares (bcn-escrow)")
P = {p: esc("keygen") for p in "SBA"}
trade_id = os.urandom(16).hex()
known = {}
for me in "SBA":
    known[me] = {}
    for o in "SBA":
        if o != me:
            known[me]["".join(sorted(me + o))] = esc("share", trade_id, P[me]["secret"], P[o]["public"])
for pair in ("AB", "AS", "BS"):
    check(known[pair[0]][pair] == known[pair[1]][pair], "pair %s derives the same share on both sides" % pair)
comm = {p: known[p[0]][p]["commitment"] for p in ("AB", "AS", "BS")}
sH = {me: esc("sum-points", *comm.values())["point"] for me in "SBA"}
check(len(set(sH.values())) == 1, "all parties compute the same sH from commitments")
sH = sH["S"]
view_seed = esc("new-view-seed")["view_seed"]  # chosen by seller, sent to B and A
addr_tool = {me: esc("address", "test", view_seed, sH)["address"] for me in "SBA"}
check(len(set(addr_tool.values())) == 1, "all parties compute the same escrow address")
eaddr = addr_tool["S"]
print("   escrow address:", eaddr)
for me in "SBA":
    alone = esc("sum-secrets", *[v["share"] for v in known[me].values()])
    check(alone["sH"] != sH, "party %s alone cannot get the escrow key" % me)

print("=== 2. joint proof of sH by seller and buyer (arbitrator offline)")
x = {"S": esc("sum-secrets", known["S"]["BS"]["share"], known["S"]["AS"]["share"])["secret"],
     "B": known["B"]["AB"]["share"]}
n = {p: esc("proof-nonce") for p in "SB"}
# round 1: commits exchanged; round 2: R revealed and checked against commits
for p in "SB":
    check(esc("proof-check-commit", n[p]["R"], n[p]["commit"])["valid"], "nonce commit of %s matches R" % p)
c = esc("proof-challenge", sH, n["S"]["R"], n["B"]["R"])["c"]
r = {p: esc("proof-respond", c, n[p]["k"], x[p])["r"] for p in "SB"}
proof = esc("proof-combine", sH, c, r["S"], r["B"])
check(proof["valid"], "combined proof verifies (check_proof_H)")
bad = esc("proof-combine", sH, c, r["S"])
check(not bad.get("valid"), "proof with only seller's part is rejected")
view_line = esc("import-view", view_seed, sH, proof["proof"])["import"]

print("=== 3. wallets")
start("miner", 9171, STOCK); maddr = addr(9171)
if bal(9171)[0] < 3 * AMOUNT: mine(30, maddr); wait_sync(9171)
print("   seller:", create("seller", STOCK, mnemonic(), "amethyst"))
start("seller", 9175, STOCK); saddr = addr(9175)
send(9171, maddr, saddr, 2 * AMOUNT); mine(12, maddr); wait_sync(9175)
out = create("esc_view", CORE, view_line, "escrow"); print("   escrow view-only:", out)
check(eaddr in out, "walletd escrow view-only wallet has the tool's address")
tampered = view_line[:-2] + ("00" if view_line[-2:] != "00" else "01")
out = create("esc_bad", CORE, tampered, "escrow")
check("proof" in out.lower() or "invalid" in out.lower() or "rejected" in out.lower(), "walletd rejects a tampered proof: " + out[-80:])
stop("esc_view")
start("esc_view", 9172, STOCK)  # stock walletd 3.5.1 opens the escrow view-only file
check(addr(9172) == eaddr, "stock walletd 3.5.1 opens the view-only escrow file")

print("=== 4. trade")
h = send(9175, saddr, eaddr, AMOUNT); mine(10, maddr); wait_sync(9172)
check(bal(9172)[0] == AMOUNT, "view-only sees the deposit: %s" % bcn(bal(9172)[0]))
# release: S sends its two shares to B; B now knows all three
b_shares = dict(known["B"]); b_shares.update(known["S"])
s_full = esc("sum-secrets", *[v["share"] for v in b_shares.values()])
check(s_full["sH"] == sH, "buyer reconstructs s after release")
full_line = esc("import-full", view_seed, s_full["secret"])["import"]
out = create("esc_full", CORE, full_line, "escrow"); print("   escrow full:", out)
check(eaddr in out, "full escrow wallet has the same address")
start("esc_full", 9173, CORE)
print("   buyer:", create("buyer", STOCK, mnemonic(), "amethyst"))
start("buyer", 9174, STOCK); baddr = addr(9174)
h = send(9173, eaddr, baddr, bal(9173)[0], sweep=True, anonymity=ANON)
print("   sweep tx", h)
mine(10, maddr); wait_sync(9174); wait_sync(9172)
got = sum(bal(9174))
check(got > AMOUNT * 0.999, "buyer received %s" % bcn(got))
check(bal(9172)[0] == 0, "view-only (stock walletd) sees the escrow spent")
ring = run(["python3", "-I", D + "/ring.py", h])
# walletd uses as many decoys as the chain offers (young testnet: fewer than requested), so only require a real ring
check("[1]" not in ring, "sweep is a ring signature with decoys (%s, requested %d)" % (ring.splitlines()[1], ANON + 1))
for nme in ("esc_view", "esc_full", "buyer", "seller", "miner"): stop(nme)
print("=== RESULT:", "ALL OK" if ok_all else "SOME CHECKS FAILED")
sys.exit(0 if ok_all else 1)
