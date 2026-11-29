#!/usr/bin/env python3
"""TEST ONLY. Runs inside a VM that is switched off hard at random moments (power cut test).
A fake walletd (this file, --wallet) writes every send_transaction to sends.log and fsyncs it BEFORE it answers:
a logged send = coins that went. The worker makes READY trades and deposits them through the real console engine
(bcnp2p.py), with a dead relay, and syncs (which writes seen.json) in between, for ever."""
import json, os, subprocess, sys, threading, time
from http.server import BaseHTTPRequestHandler, HTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
D = os.path.join(HERE, "data")
PK = "79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798"


class W(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_POST(self):
        q = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        m = q["method"]
        if m == "create_transaction":
            dst = q["params"]["transaction"]["transfers"][0]["address"]
            r = {"result": {"binary_transaction": "00" + dst, "transaction": {"hash": dst.ljust(64, "0")[:64], "fee": 1000}}}
        elif m == "send_transaction":
            with open(os.path.join(HERE, "sends.log"), "a") as f:
                f.write(q["params"]["binary_transaction"][2:] + "\n"); f.flush(); os.fsync(f.fileno())
            r = {"result": {"send_result": "broadcast"}}
        elif m == "get_addresses": r = {"result": {"addresses": ["bcnZfake"]}}
        elif m == "get_status": r = {"result": {"top_block_height": 100}}
        else: r = {"error": {"code": -1, "message": "x"}}
        b = json.dumps(dict(r, id=1, jsonrpc="2.0")).encode()
        self.send_response(200); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)


def save(key, state):
    t = dict(key=key, offer_id=key, role="maker", side="seller", state=state, amount="1000", coin="BTC", total="0.01",
             address="bcnZescrow" + key, proto="escrow", pv=2, nostr_sk="01" * 32, peer_pk=PK, trade_id="5" * 64, created=int(time.time()))
    p = os.path.join(D, "trades", key + ".json")
    with open(p + ".tmp", "w") as f: json.dump(t, f); f.flush(); os.fsync(f.fileno())
    os.replace(p + ".tmp", p)


def main():
    threading.Thread(target=HTTPServer(("127.0.0.1", 19600), W).serve_forever, daemon=True).start()
    os.makedirs(os.path.join(D, "trades"), exist_ok=True)
    cfg = os.path.join(D, "config.json")
    if not os.path.exists(cfg):
        # what "init" writes, without bcn-escrow (not in this VM): written by the engine's own code
        sys.path.insert(0, HERE); import bcnp2p, nostr
        c = bcnp2p.Ctx(D); c.cfg = {"name": "pc", "nostr_sk": nostr.new_secret(), "relays": ["ws://127.0.0.1:9"], "net": "test",
                                    "walletd": "http://127.0.0.1:19600", "node": "127.0.0.1:19600", "bin": "/nonexistent", "arbiters": None,
                                    "escrow_sk": "11" * 32, "escrow_pub": "22" * 32}
        c.save_cfg()
    n = len(os.listdir(os.path.join(D, "trades")))
    while True:
        key = "%08x" % int(time.time() * 1000 % 0xffffffff) + os.urandom(12).hex()
        save(key, "READY")
        subprocess.run([sys.executable, "-I", os.path.join(HERE, "bcnp2p.py"), "-d", D, "deposit", key], capture_output=True, timeout=60)
        n += 1
        if n % 3 == 0: subprocess.run([sys.executable, "-I", os.path.join(HERE, "bcnp2p.py"), "-d", D, "sync"], capture_output=True, timeout=60)


if __name__ == "__main__":
    main()
