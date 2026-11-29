# Console engine: deposit with a dead relay sends the coins once; walletd refusing leaves the trade READY;
# a waiting message goes out later. Fake walletd on 127.0.0.1:19556. TEST ONLY.
import json, os, shutil, sys, tempfile, threading, types
from http.server import BaseHTTPRequestHandler, HTTPServer
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bcnp2p

calls, mode, good = [], {"send": "ok"}, [True]
PK = "79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798"


class W(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_POST(self):
        m = json.loads(self.rfile.read(int(self.headers["Content-Length"])))["method"]; calls.append(m)
        r = {"get_addresses": {"result": {"addresses": ["bcnZfake"]}},
             "create_transaction": {"result": {"binary_transaction": "00", "transaction": {"hash": "d" * 64, "fee": 158000}}},
             "send_transaction": {"result": {"send_result": "broadcast"}} if mode["send"] == "ok" else {"error": {"code": -1, "message": "refused"}}}
        b = json.dumps(dict(r.get(m, {"error": {"code": -1, "message": "x"}}), id=1, jsonrpc="2.0")).encode()
        self.send_response(200); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)


def check(c, w):
    print("   [%s] %s" % ("ok" if c else "FAIL", w))
    if not c: good[0] = False


def sends(): return calls.count("send_transaction")


def run(f, **kw):
    try: f(ctx, types.SimpleNamespace(**kw)); return 0
    except SystemExit as e: return e.code


srv = HTTPServer(("127.0.0.1", 19556), W); threading.Thread(target=srv.serve_forever, daemon=True).start()
d = tempfile.mkdtemp(prefix="bcnp2p-cli-dep-")
try:
    os.makedirs(os.path.join(d, "trades"))
    json.dump({"net": "test", "relays": ["ws://127.0.0.1:9"], "walletd": "http://127.0.0.1:19556", "node": "127.0.0.1:19556",
               "nostr_sk": "02" * 32, "bin": "."}, open(os.path.join(d, "config.json"), "w"))
    ctx = bcnp2p.Ctx(d); k = "ab" * 16
    base = dict(key=k, offer_id=k, role="maker", side="seller", state="READY", amount="1000", coin="BTC", total="0.01",
                address="bcnZescrow", proto="escrow", pv=2, nostr_sk="01" * 32, peer_pk=PK, trade_id="5" * 64)

    print("=== 1. relay dead: coins go once")
    ctx.save(dict(base)); run(bcnp2p.cmd_deposit, offer=k); t = ctx.load(k)
    check(t["state"] == "LOCKED" and sends() == 1 and len(t.get("outbox", [])) == 1, "LOCKED, sent once, message waits (%d send)" % sends())
    check(t.get("deposit_fee") == 158000 and t.get("deposit_tx") == "d" * 64, "fee and transaction kept")
    rc = run(bcnp2p.cmd_deposit, offer=k)
    check(rc == 1 and sends() == 1, "a second deposit is refused (exit %s, %d send)" % (rc, sends()))

    print("=== 2. walletd refuses")
    mode["send"] = "refuse"; ctx.save(dict(base)); rc = run(bcnp2p.cmd_deposit, offer=k); t = ctx.load(k)
    check(rc == 1 and t["state"] == "READY" and "deposit_tx" not in t, "back to READY, nothing recorded as deposited")

    print("=== 3. paid and release with a dead relay: state kept, messages wait in order")
    ctx.save(dict(base, side="buyer", state="FUNDED")); run(bcnp2p.cmd_paid, offer=k, xtxid="test-1"); t = ctx.load(k)
    check(t["state"] == "PAID" and len(t["outbox"]) == 1 and json.loads(t["outbox"][0]["msg"])["t"] == "paid", "PAID, message waits")
    ctx.save(dict(t, side="seller", shares={"SA": {"share": "aa"}})); run(bcnp2p.cmd_release, offer=k); t = ctx.load(k)
    check(t["state"] == "RELEASED" and [json.loads(x["msg"])["t"] for x in t["outbox"]] == ["paid", "release"], "RELEASED, queue in order")

    print("=== 4. the queue goes out when a relay answers (the stand relay)")
    ctx.cfg["relays"] = ["wss://p2p-test.bytecoin.community/relay"]
    bcnp2p.flush(ctx, t); t = ctx.load(k)
    check("outbox" not in t and sum("waiting message delivered" in x for x in t["log"]) == 2, "both delivered, queue empty")
finally:
    srv.shutdown(); shutil.rmtree(d, ignore_errors=True)
print("=== RESULT: " + ("ALL OK" if good[0] else "SOME CHECKS FAILED"))
