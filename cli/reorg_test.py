#!/usr/bin/env python3
"""TEST ONLY, on an isolated testnet (166). A chain reorganisation with a double spend by the seller:
two nodes (A, B) see only each other; after the escrow key is made, B is cut off; on A the seller deposits and the
deposit gets 8 confirmations (buyer FUNDED); on B a copy of the seller's wallet spends the same coins elsewhere and
B mines a longer chain; B comes back, A switches to B's chain, the deposit is gone. The buyer must not stay FUNDED.
Usage: reorg_test.py BIN_DIR WORK_DIR"""
import glob, json, os, shutil, socket, subprocess, sys, threading, time, urllib.request

BIN, W = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
HERE = os.path.dirname(os.path.abspath(__file__))
CLI = [sys.executable, "-I", os.path.join(HERE, "bcnp2p.py")]
RELAY, NODE_A, NODE_B = "ws://127.0.0.1:7447", "127.0.0.1:9081", "127.0.0.1:9091"
procs, ok_all, nodes = [], [True], {}
ENV = dict(os.environ, BCNP2P_RECHECK_SEC=os.environ.get("REORG_RECHECK", "0"))   # REORG_RECHECK=99999999999: without the re-check (must fail)   # the buyer looks at the escrow at every sync here


def check(c, w):
    print("   [%s] %s" % ("ok" if c else "FAIL", w), flush=True)
    if not c: ok_all[0] = False


def rpc(port, method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%d/json_rpc" % port, headers={"Content-Type": "application/json"},
                                 data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=120).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]


def bg(args, inp=None, name="p"):
    p = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=open(os.path.join(W, name + ".log"), "a"), stderr=subprocess.STDOUT, text=True)
    if inp: p.stdin.write(inp)
    p.stdin.close(); procs.append(p); return p


def wait(pred, what, n=180):
    for _ in range(n):
        try:
            if pred(): return True
        except (OSError, RuntimeError, ValueError): pass
        time.sleep(1)
    raise RuntimeError("timeout: " + what)


def node(name, rpcport, p2pport, peer):
    if name in nodes: nodes[name].terminate(); nodes[name].wait(30)
    nodes[name] = bg([BIN + "/bytecoind", "--net=test", "--data-folder=" + W + "/node" + name, "--bytecoind-bind-address=127.0.0.1:%d" % rpcport,
                      "--p2p-bind-address=127.0.0.1:%d" % p2pport, "--p2p-external-port=0", "--exclusive-node-address=" + peer], name="node" + name)
    wait(lambda: rpc(rpcport, "get_status"), "node " + name)


class Gate:
    """A TCP link between the two nodes that can be cut and joined again without restarting a node (a restarted
    short testnet chain may start again from block 1)."""
    def __init__(self, port, to):
        self.open, self.conns, self.to = True, [], to
        self.s = socket.socket(); self.s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); self.s.bind(("127.0.0.1", port)); self.s.listen(16)
        threading.Thread(target=self.accept, daemon=True).start()

    def accept(self):
        while True:
            c, _ = self.s.accept()
            if not self.open: c.close(); continue
            try: u = socket.create_connection(("127.0.0.1", self.to))
            except OSError: c.close(); continue
            self.conns += [c, u]
            for a, b in ((c, u), (u, c)): threading.Thread(target=self.pump, args=(a, b), daemon=True).start()

    def pump(self, a, b):
        try:
            while True:
                d = a.recv(65536)
                if not d or not self.open: break
                b.sendall(d)
        except OSError: pass
        for x in (a, b):
            try: x.close()
            except OSError: pass

    def cut(self):
        self.open = False
        for c in self.conns:
            try: c.shutdown(socket.SHUT_RDWR); c.close()
            except OSError: pass
        self.conns = []

    def join(self): self.open = True


def st(port): s = rpc(port, "get_status"); return s["top_block_height"], s["top_block_hash"]
def mine(n, nodeaddr): subprocess.run([BIN + "/minerd", "--wallet-address=" + MADDR, "--bytecoind-address=" + nodeaddr, "--limit=%d" % n], capture_output=True)


def wallet(name, port, nodeaddr, nodeport, create=True):
    f = os.path.join(W, name + ".wallet")
    if create:
        mn = subprocess.run([BIN + "/walletd", "--create-mnemonic"], capture_output=True, text=True).stdout.strip().splitlines()[-1]
        subprocess.run([BIN + "/walletd", "--net=test", "--wallet-file=" + f, "--create-wallet", "--data-folder=" + W + "/wd-" + name],
                       input="%s\n\nx\nx\n" % mn, capture_output=True, text=True)
    bg([BIN + "/walletd", "--net=test", "--wallet-file=" + f, "--data-folder=" + W + "/wd-" + name, "--bytecoind-remote-address=" + nodeaddr,
        "--walletd-bind-address=127.0.0.1:%d" % port], "x\n\n", "w-" + name)
    wait(lambda: rpc(port, "get_status")["top_block_height"] == st(nodeport)[0], "wallet " + name)
    return rpc(port, "get_addresses")["addresses"][0]


def synced(port, nodeport=9081): wait(lambda: rpc(port, "get_status")["top_block_height"] == st(nodeport)[0], "sync %d" % port)
def bal(port): b = rpc(port, "get_balance"); return b["spendable"], b.get("locked_or_unconfirmed", 0)


def cli(who, *args):
    r = subprocess.run(CLI + ["-d", os.path.join(W, who)] + list(args), capture_output=True, text=True, env=ENV)
    out = (r.stdout + r.stderr).strip()
    for line in out.splitlines(): print("     %s> %s" % (who, line), flush=True)
    return r.returncode, out


def trade(who, key): ts = [json.load(open(p)) for p in glob.glob(os.path.join(W, who, "trades", key + "*.json"))]; return ts[0] if ts else None
def state(who, key): t = trade(who, key); return t["state"] if t else None


def sync_until(pred, what, rounds=12):
    for _ in range(rounds):
        for who in ("seller", "buyer", "arb1", "arb2"): cli(who, "sync")
        if pred(): return True
    check(False, what); return False


try:
    shutil.rmtree(W, ignore_errors=True)
    for d in ("nodeA", "nodeB", "wd-miner", "wd-seller", "wd-buyer"): os.makedirs(os.path.join(W, d))
    print("=== 0. two nodes that see only each other, coins")
    bg([sys.executable, "-I", os.path.join(HERE, "relay.py"), "127.0.0.1", "7447"], name="relay")
    gates = [Gate(9095, 9080), Gate(9096, 9090)]          # B reaches A through 9095, A reaches B through 9096
    node("A", 9081, 9080, "127.0.0.1:9096"); node("B", 9091, 9090, "127.0.0.1:9095")
    MADDR = wallet("miner", 9371, NODE_A, 9081)
    mine(40, NODE_A); synced(9371)
    wait(lambda: st(9091) == st(9081), "B follows A")
    check(st(9091) == st(9081), "node B follows node A (height %d)" % st(9081)[0])
    SADDR, BADDR = wallet("seller", 9372, NODE_A, 9081), wallet("buyer", 9373, NODE_A, 9081)
    tx = rpc(9371, "create_transaction", {"transaction": {"transfers": [{"address": SADDR, "amount": 3000 * 10**8}]}, "spend_addresses": [MADDR], "change_address": MADDR})
    rpc(9371, "send_transaction", {"binary_transaction": tx["binary_transaction"]})
    mine(12, NODE_A); synced(9372); synced(9373)
    print("=== 1. the trade up to READY")
    ids = {}
    for who, port in (("seller", 9372), ("buyer", 9373), ("arb1", 9372), ("arb2", 9372)):
        cli(who, "init", "--name", who, "--relay", RELAY, "--walletd", "http://127.0.0.1:%d" % port, "--node", NODE_A, "--bin", BIN, "--arbiters", os.path.join(W, "arbiters.json"))
        ids[who] = json.loads(cli(who, "whoami")[1].splitlines()[-1])
    json.dump([{"name": w, "nostr": ids[w]["nostr"], "escrow": ids[w]["escrow"]} for w in ("arb1", "arb2")], open(os.path.join(W, "arbiters.json"), "w"))
    out = cli("seller", "offer", "--side", "sell", "--amount", "1000", "--coin", "BTC", "--total", "0.01", "--xaddr", "tb1qreorg")[1]
    key = out.split("offer ")[-1].split(":")[0].strip()
    time.sleep(2); cli("buyer", "take", key[:10])
    if not sync_until(lambda: state("seller", key) == "READY" and state("buyer", key) == "READY", "both READY"): raise RuntimeError("no escrow")
    check(True, "escrow key ready on both")

    print("=== 2. fork: node B cut off; a copy of the seller's wallet waits for it")
    fork_h = st(9081)[0]
    for g in gates: g.cut()                                  # B now sees nobody (no restart: the chains stay)
    time.sleep(5)
    shutil.copy(os.path.join(W, "seller.wallet"), os.path.join(W, "seller2.wallet")); shutil.copytree(os.path.join(W, "wd-seller"), os.path.join(W, "wd-seller2"))
    print("=== 3. on A: the seller deposits, 8 confirmations, the buyer sees FUNDED")
    cli("seller", "deposit", key)
    check(state("seller", key) == "LOCKED", "seller deposited (LOCKED)")
    mine(8, NODE_A); synced(9373)
    for _ in range(10):
        cli("buyer", "sync")
        if state("buyer", key) == "FUNDED": break
        mine(1, NODE_A); time.sleep(2)
    check(state("buyer", key) == "FUNDED", "buyer FUNDED after %d blocks on A" % (st(9081)[0] - fork_h))

    print("=== 4. on B (cut off): the same coins spent elsewhere, a longer chain")
    S2 = wallet("seller2", 9382, NODE_B, 9091, create=False)
    sp, _ = bal(9382)
    check(sp >= 2000 * 10**8, "the seller's copy on B still has the coins the deposit spent on A (%.2f BCN)" % (sp / 1e8))
    tx2 = rpc(9382, "create_transaction", {"transaction": {"transfers": [{"address": MADDR, "amount": sp - 10**8}]}, "spend_addresses": [S2], "change_address": S2})
    rpc(9382, "send_transaction", {"binary_transaction": tx2["binary_transaction"]})
    need = st(9081)[0] - fork_h + 6
    mine(need, NODE_B)
    check(st(9091)[0] > st(9081)[0], "B's chain is longer (%d vs %d)" % (st(9091)[0], st(9081)[0]))

    print("=== 5. B comes back: A switches to B's chain")
    for g in gates: g.join()
    try: wait(lambda: st(9081) == st(9091), "A takes B's chain", 300); switched = True
    except RuntimeError: switched = False
    check(switched, "node A reorganised to B's chain (height %d, depth %d)" % (st(9081)[0], st(9081)[0] - fork_h))
    synced(9373); synced(9372)

    print("=== 6. the buyer")
    for _ in range(3): cli("buyer", "sync")
    b = trade("buyer", key)
    check(b["state"] == "LOCKED", "the buyer is no longer FUNDED: %s" % b["state"])
    check(b.get("deposit_vanished") and any("no longer in the chain" in l for l in b.get("log", [])), "the buyer is told: do NOT pay")
    rc, o = cli("buyer", "paid", key, "--xtxid", "x")
    check(rc != 0, "'paid' is refused now")
finally:
    for p in procs:
        try: p.terminate()
        except OSError: pass
    for p in procs:
        try: p.wait(20)
        except Exception: p.kill()
print("=== RESULT: " + ("ALL OK" if ok_all[0] else "SOME CHECKS FAILED"))
