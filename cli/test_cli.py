#!/usr/bin/env python3
"""End-to-end test of the bcn-p2p console prototype on an isolated testnet (166). TEST ONLY.
Starts: test relay, bytecoind --net=test (fresh chain), miner/seller/buyer walletd; two arbitrators.
Scenarios: 1 release, 2 buyer wins dispute (buyer is maker), 3 seller wins dispute, + chat.
Usage: test_cli.py BIN_DIR WORK_DIR"""
import glob, hashlib, json, os, shutil, subprocess, sys, time, urllib.request

BIN, W = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
HERE = os.path.dirname(os.path.abspath(__file__))
CLI = [sys.executable, "-I", os.path.join(HERE, "bcnp2p.py")]
RELAY, NODE = "ws://127.0.0.1:7447", "127.0.0.1:9081"
procs, ok_all = [], True


def check(cond, what):
    global ok_all
    print("   [%s] %s" % ("ok" if cond else "FAIL", what), flush=True)
    ok_all &= bool(cond)


def rpc(port, method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%d/json_rpc" % port, headers={"Content-Type": "application/json"},
                                 data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=120).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]


def bg(args, inp=None, name="p"):
    f = open(os.path.join(W, name + ".log"), "w")
    p = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=f, stderr=subprocess.STDOUT, text=True)
    if inp: p.stdin.write(inp)
    p.stdin.close()
    procs.append(p)
    return p


def height(): return rpc(9081, "get_status")["top_block_height"]


def wait(pred, what, n=120):
    for _ in range(n):
        try:
            if pred(): return True
        except (OSError, RuntimeError, ValueError): pass
        time.sleep(1)
    raise RuntimeError("timeout: " + what)


def wallet(name, port):
    f = os.path.join(W, name + ".wallet")
    mn = subprocess.run([BIN + "/walletd", "--create-mnemonic"], capture_output=True, text=True).stdout.strip().splitlines()[-1]
    subprocess.run([BIN + "/walletd", "--net=test", "--wallet-file=" + f, "--create-wallet", "--data-folder=" + W + "/wd-" + name],
                   input="%s\n\nx\nx\n" % mn, capture_output=True, text=True)
    bg([BIN + "/walletd", "--net=test", "--wallet-file=" + f, "--data-folder=" + W + "/wd-" + name,
        "--bytecoind-remote-address=" + NODE, "--walletd-bind-address=127.0.0.1:%d" % port], "x\n\n", "w-" + name)
    wait(lambda: rpc(port, "get_status")["top_block_height"] == height(), "wallet " + name)
    return rpc(port, "get_addresses")["addresses"][0]


def synced(port): wait(lambda: rpc(port, "get_status")["top_block_height"] == height(), "sync %d" % port)
def bal(port): b = rpc(port, "get_balance"); return b["spendable"] + b.get("locked_or_unconfirmed", 0)


def mine(n):
    subprocess.run([BIN + "/minerd", "--wallet-address=" + MADDR, "--bytecoind-address=" + NODE, "--limit=%d" % n],
                   capture_output=True)


def cli(who, *args):
    r = subprocess.run(CLI + ["-d", os.path.join(W, who)] + list(args), capture_output=True, text=True)
    out = (r.stdout + r.stderr).strip()
    for line in out.splitlines(): print("     %s> %s" % (who, line), flush=True)
    return r.returncode, out


def trade(who, key=None):
    ts = [json.load(open(p)) for p in glob.glob(os.path.join(W, who, "trades", "*.json"))]
    return [t for t in ts if key is None or t["key"].startswith(key)]


def state(who, key): t = trade(who, key); return t[0]["state"] if t else None


def sync_until(pred, what, rounds=12):
    for _ in range(rounds):
        for who in ("seller", "buyer", "arb1", "arb2"): cli(who, "sync")
        if pred(): return True
    check(False, "protocol reached: " + what); return False


try:
    shutil.rmtree(W, ignore_errors=True)
    for d in ("node", "wd-miner", "wd-seller", "wd-buyer"): os.makedirs(os.path.join(W, d))
    print("=== 0. infrastructure")
    bg([sys.executable, "-I", os.path.join(HERE, "relay.py"), "127.0.0.1", "7447"], name="relay")
    bg([BIN + "/bytecoind", "--net=test", "--data-folder=" + W + "/node", "--bytecoind-bind-address=" + NODE,
        "--p2p-bind-address=127.0.0.1:9080", "--p2p-external-port=0"], name="node")
    wait(lambda: height() >= 0, "node")
    MADDR = wallet("miner", 9371)
    mine(40); synced(9371)
    SADDR, BADDR = wallet("seller", 9372), wallet("buyer", 9373)
    for addr, amt in ((SADDR, 3000), (BADDR, 10)):
        tx = rpc(9371, "create_transaction", {"transaction": {"transfers": [{"address": addr, "amount": amt * 10**8}]},
                                              "spend_addresses": [MADDR], "change_address": MADDR})
        rpc(9371, "send_transaction", {"binary_transaction": tx["binary_transaction"]})
    mine(12); synced(9372); synced(9373)
    print("   seller %.2f BCN, buyer %.2f BCN" % (bal(9372) / 1e8, bal(9373) / 1e8))

    print("=== 1. users and the elected arbitrator list")
    ids = {}
    for who, port in (("seller", 9372), ("buyer", 9373), ("arb1", 9372), ("arb2", 9372)):
        cli(who, "init", "--name", who, "--relay", RELAY, "--walletd", "http://127.0.0.1:%d" % port, "--node", NODE,
            "--bin", BIN, "--arbiters", os.path.join(W, "arbiters.json"))
        ids[who] = json.loads(cli(who, "whoami")[1].splitlines()[-1])
    json.dump([{"name": w, "nostr": ids[w]["nostr"], "escrow": ids[w]["escrow"]} for w in ("arb1", "arb2")],
              open(os.path.join(W, "arbiters.json"), "w"), indent=1)

    def run_until_ready(sk, bk):
        return sync_until(lambda: state("seller", sk) == "READY" and state("buyer", bk) == "READY", "both READY")

    def common_checks(key):
        s, b = trade("seller", key)[0], trade("buyer", key)[0]
        check(s["trade_id"] == b["trade_id"] and s["address"] == b["address"] and s["sH"] == b["sH"],
              "seller and buyer agree on trade id, escrow key and address")
        check(s["arb"] == b["arb"], "both picked the same arbitrator (%s)" % s["arb"]["name"])
        arb = s["arb"]["name"]; other = "arb2" if arb == "arb1" else "arb1"
        check(len(trade(arb, s["trade_id"])) == 1 and not trade(other, s["trade_id"]),
              "only the assigned arbitrator took the trade")
        return s, b, arb

    print("=== 1b. trade protocols (offer tags proto/pv)")
    sys.path.insert(0, HERE)
    import bcnp2p, nostr  # noqa: E402
    rc, out = cli("seller", "offer", "--proto", "swap", "--side", "sell", "--amount", "10", "--coin", "BTC",
                  "--total", "0.001", "--xaddr", "tb1qx")
    check(rc != 0 and "not available" in out, "a swap offer cannot be created yet")
    check(bcnp2p.trade_id_of("o", "m", "t") == hashlib.sha256(b"bcn-p2p-trade-v1|o|m|t").hexdigest(),
          "escrow v1 trade id unchanged (offers of older clients)")
    check(bcnp2p.trade_id_of("o", "m", "t", "escrow", 2) != bcnp2p.trade_id_of("o", "m", "t", "swap", 2),
          "v2 trade ids differ between protocols")

    def raw_offer(extra):
        oid, nm = os.urandom(16).hex(), os.urandom(32).hex()
        tags = [["d", oid], ["k", "sell"], ["f", "BTC"], ["s", "pending"], ["amt", "10"], ["fa", "0.001"], ["pm", "BTC"],
                ["network", "test"], ["layer", "onchain"], ["y", bcnp2p.APP], ["z", "order"],
                ["mc", hashlib.sha256(bytes.fromhex(nm)).hexdigest()], ["expiration", str(int(time.time()) + 3600)]] + extra
        nostr.publish([RELAY], nostr.make_event(nostr.new_secret(), bcnp2p.K_OFFER, "", tags))
        return oid

    swap_id = raw_offer([["proto", "swap"], ["pv", "1"]])
    legacy_id = raw_offer([])
    future_id = raw_offer([["proto", "escrow"], ["pv", "9"]])
    rc, out = cli("buyer", "offers")
    line = lambda oid: ([x for x in out.splitlines() if oid in x] or [""])[0]
    check("[swap v1 (not supported yet)]" in line(swap_id), "a swap offer is listed and marked not supported yet")
    check("[escrow v1]" in line(legacy_id), "an offer without proto tags is listed as escrow v1")
    check("not supported yet" in line(future_id), "an unknown protocol version is marked not supported")
    rc, out = cli("buyer", "offers", "--proto", "swap")
    check(swap_id in out and legacy_id not in out, "offers can be filtered by protocol")
    rc, out = cli("buyer", "take", swap_id[:10])
    check(rc != 0 and not trade("buyer", swap_id), "a swap offer cannot be taken yet")
    rc, out = cli("buyer", "take", future_id[:10])
    check(rc != 0 and not trade("buyer", future_id), "an offer of an unknown protocol version cannot be taken")
    cli("buyer", "take", legacy_id[:10])
    lt = trade("buyer", legacy_id)
    check(lt and (lt[0]["proto"], lt[0]["pv"]) == ("escrow", 1), "taking an escrow v1 offer keeps v1 (old makers still work)")
    for oid in (legacy_id,):  # nobody answers that take: drop it so later syncs stay quiet
        for p in glob.glob(os.path.join(W, "buyer", "trades", oid + "*.json")): os.remove(p)

    print("=== 2. scenario 1: seller is maker, release")
    rc, out = cli("seller", "offer", "--side", "sell", "--amount", "1000", "--coin", "BTC", "--total", "0.0125",
                  "--xaddr", "tb1qtestaddressseller")
    k1 = out.split()[1].rstrip(":")
    rc, out = cli("buyer", "offers")
    check(k1 in out, "buyer sees the offer on the relay")
    check("[escrow v2]" in out, "offer is tagged trade protocol escrow v2")
    cli("buyer", "take", k1[:10])
    run_until_ready(k1, k1)
    s, b, arb = common_checks(k1)
    v2 = hashlib.sha256(("bcn-p2p-trade-v2|escrow|2|%s|%s|%s" % (s["offer_id"], s["nonce_m"], s["nonce_t"])).encode()).hexdigest()
    check(s["trade_id"] == v2, "trade id is v2 (binds protocol and version)")
    cli("buyer", "take", k1[:10])
    rc, out = cli("buyer", "offers"); check(k1 not in out, "taken offer is no longer listed as open")
    cli("seller", "chat", k1[:10], "hello from seller"); rc, out = cli("buyer", "sync")
    check("hello from seller" in out, "encrypted chat delivered")
    b0 = bal(9373)
    cli("seller", "deposit", k1[:10]); mine(10); synced(9372)
    sync_until(lambda: state("buyer", k1) == "FUNDED", "buyer sees deposit (view-only escrow wallet)")
    cli("buyer", "paid", k1[:10], "--xtxid", "btc-test-tx-1")
    sync_until(lambda: state("seller", k1) == "PAID", "seller sees paid")
    cli("seller", "release", k1[:10])
    sync_until(lambda: state("buyer", k1) == "CLAIMABLE", "buyer can claim")
    cli("buyer", "claim", k1[:10]); mine(10); synced(9373)
    got = bal(9373) - b0
    check(got > 999.99 * 10**8, "buyer received %.8f BCN" % (got / 1e8))
    sync_until(lambda: state("seller", k1) == "CLOSED", "seller sees the escrow claimed")

    print("=== 3. scenario 2: buyer is maker (buy offer, XMR), seller does not release, buyer wins dispute")
    rc, out = cli("buyer", "offer", "--side", "buy", "--amount", "500", "--coin", "XMR", "--total", "0.4")
    k2 = out.split()[1].rstrip(":")
    cli("seller", "take", k2[:10], "--xaddr", "4AtestXMRaddressseller")
    run_until_ready(k2, k2)
    s, b, arb = common_checks(k2)
    b0 = bal(9373)
    cli("seller", "deposit", k2[:10]); mine(10); synced(9372)
    sync_until(lambda: state("buyer", k2) == "FUNDED", "buyer sees deposit")
    cli("buyer", "paid", k2[:10], "--xtxid", "xmr-test-tx-2")
    sync_until(lambda: state("seller", k2) == "PAID", "seller sees paid")
    cli("buyer", "dispute", k2[:10], "--reason", "paid 0.4 XMR, seller silent")
    tid = s["trade_id"]
    sync_until(lambda: state(arb, tid) == "DISPUTE", "arbitrator sees dispute")
    rc, out = cli("seller", "claim", k2[:10]); check(rc != 0, "seller alone cannot claim")
    cli(arb, "resolve", tid[:12], "buyer", "--note", "XMR tx proof checked")
    sync_until(lambda: state("buyer", k2) == "CLAIMABLE" and state("seller", k2) == "LOST", "buyer wins")
    cli("buyer", "claim", k2[:10]); mine(10); synced(9373)
    got = bal(9373) - b0
    check(got > 499.99 * 10**8, "buyer received %.8f BCN after dispute" % (got / 1e8))

    print("=== 4. scenario 3: buyer never pays, seller wins dispute and gets BCN back")
    rc, out = cli("seller", "offer", "--side", "sell", "--amount", "700", "--coin", "GRAM", "--total", "300",
                  "--xaddr", "UQtestTONaddressseller")
    k3 = out.split()[1].rstrip(":")
    cli("buyer", "take", k3[:10])
    run_until_ready(k3, k3)
    s, b, arb = common_checks(k3)
    cli("seller", "deposit", k3[:10]); mine(10); synced(9372)
    s0 = bal(9372)
    sync_until(lambda: state("buyer", k3) == "FUNDED", "buyer sees deposit")
    cli("seller", "dispute", k3[:10], "--reason", "no GRAM received in 60 min")
    tid = s["trade_id"]
    sync_until(lambda: state(arb, tid) == "DISPUTE", "arbitrator sees dispute")
    cli(arb, "resolve", tid[:12], "seller", "--note", "no GRAM payment shown")
    sync_until(lambda: state("seller", k3) == "CLAIMABLE", "seller wins")
    cli("seller", "claim", k3[:10]); mine(10); synced(9372)
    got = bal(9372) - s0
    check(got > 699.99 * 10**8, "seller got back %.8f BCN" % (got / 1e8))
    print("=== status")
    for w in ("seller", "buyer", "arb1", "arb2"): cli(w, "status")
finally:
    for p in procs:
        p.terminate()
    for p in procs:
        try: p.wait(15)
        except subprocess.TimeoutExpired: p.kill()
print("=== RESULT:", "ALL OK" if ok_all else "SOME CHECKS FAILED")
sys.exit(0 if ok_all else 1)
