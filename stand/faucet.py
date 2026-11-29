#!/usr/bin/env python3
"""Faucet of the public BCN P2P TEST stand: POST /faucet {"address": "..."} -> test BCN (worthless).
Limits: one payout per address per day, 50 payouts a day (no limit per IP since 25.11.2026). No request log.
Usage: faucet.py PORT WALLETD_PORT"""
import json, re, sys, threading, time, urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT, WPORT = int(sys.argv[1]), int(sys.argv[2])
AMOUNT, DAY_MAX = 3000 * 10**8, 50
ADDR = re.compile(r"^[A-Za-z0-9]{90,120}$")
lock, by_addr, days = threading.Lock(), {}, []


def rpc(method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%d/json_rpc" % WPORT, headers={"Content-Type": "application/json"},
                                 data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=60).read())
    if "error" in r: raise RuntimeError("wallet: %s" % r["error"].get("message", "error"))
    return r["result"]


def pay(addr):
    now = time.time()
    with lock:
        for k in [k for k, t in by_addr.items() if t < now - 86400]: del by_addr[k]
        days[:] = [t for t in days if t > now - 86400]
        if addr in by_addr: return 429, {"error": "one payout per day to one address"}
        if len(days) >= DAY_MAX: return 429, {"error": "the faucet is empty for today"}
        src = rpc("get_addresses")["addresses"][0]
        tx = rpc("create_transaction", {"transaction": {"transfers": [{"address": addr, "amount": AMOUNT}]},
                                        "spend_addresses": [src], "change_address": src})
        rpc("send_transaction", {"binary_transaction": tx["binary_transaction"]})
        by_addr[addr] = now; days.append(now)
        return 200, {"sent": AMOUNT // 10**8, "tx": tx["transaction"]["hash"]}


class H(BaseHTTPRequestHandler):
    timeout = 15

    def do_POST(self):
        try:
            n = int(self.headers.get("Content-Length") or 0)
            if self.path != "/faucet" or not 0 < n <= 1024: return self.out(400, {"error": "bad request"})
            m = json.loads(self.rfile.read(n))
            addr = m.get("address") if isinstance(m, dict) else None
            if not isinstance(addr, str) or not ADDR.match(addr): return self.out(400, {"error": "bad address"})
            self.out(*pay(addr))
        except ValueError: self.out(400, {"error": "bad request"})
        except (OSError, RuntimeError) as e: self.out(503, {"error": str(e)[:200]})

    def out(self, code, obj):
        b = json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    def log_message(self, *a): pass


ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()
