# -*- coding: utf-8 -*-
# WalletdPool watchdog: a walletd stuck behind the node (walletd 3.5.1 after a long network outage, 03-04.12.2026)
# is stopped and started again by the next call. Part 1: fake node and walletd over HTTP. Part 2 (with WALLETD=path):
# a real walletd whose node does not answer is stopped by the watchdog and the next url() starts it again.
#   python3 tests/test_walletd_watchdog.py                # part 1
#   WALLETD=/path/to/walletd python3 tests/test_walletd_watchdog.py
import http.server
import json
import logging
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
os.environ["BCN_WALLETD_STALL_SECONDS"] = "0"  # no background thread: passes are run by hand
from basicswap.interface.bcn import walletd as W  # noqa: E402

log = logging.getLogger("t")
logging.basicConfig(level=logging.INFO, format="%(message)s")
ok = True


def check(name, cond):
    global ok
    print(("OK   " if cond else "FAIL ") + name)
    ok = ok and bool(cond)


class Fake:
    """An HTTP JSON-RPC server answering get_status with self.status (None = HTTP 503)."""

    def __init__(self, status):
        self.status = status
        fake = self

        class H(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                self.rfile.read(int(self.headers["Content-Length"]))
                if fake.status is None:
                    self.send_response(503)
                    self.end_headers()
                    return
                b = json.dumps({"jsonrpc": "2.0", "id": 1, "result": fake.status}).encode()
                self.send_response(200)
                self.send_header("Content-Length", str(len(b)))
                self.end_headers()
                self.wfile.write(b)

            def log_message(self, *a):
                pass

        self.srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
        self.url = "http://127.0.0.1:%d" % self.srv.server_address[1]
        threading.Thread(target=self.srv.serve_forever, daemon=True).start()


class FakeProc:
    def __init__(self):
        self.alive = True

    def poll(self):
        return None if self.alive else 0

    def terminate(self):
        self.alive = False

    def kill(self):
        self.alive = False

    def wait(self, t=None):
        return 0


def part1():
    tmp = tempfile.mkdtemp()
    node = Fake({"top_block_height": 1000})
    good = Fake({"top_block_height": 999, "lower_level_error": ""})
    stuck = Fake({"top_block_height": 900, "lower_level_error": "CONNECTION_FAILED"})
    sync = Fake({"top_block_height": 100, "lower_level_error": ""})
    pool = W.WalletdPool(bindir=tmp, datadir=tmp, net="test", node=node.url, log=log)
    pool.stall_seconds = 600
    procs = {n: FakeProc() for n in ("main", "stuck", "sync")}
    pool._procs = {"main": [procs["main"], good.url, 0], "stuck": [procs["stuck"], stuck.url, 0],
                   "sync": [procs["sync"], sync.url, 0]}
    t = 10000.0
    check("first pass stops nothing", pool.check_stalled(t) == [])
    sync.status = {"top_block_height": 400, "lower_level_error": ""}
    check("before the stall time nothing is stopped", pool.check_stalled(t + 300) == [])
    sync.status = {"top_block_height": 700, "lower_level_error": ""}
    # the node goes down for a long time: nothing is stopped, the stall time starts again after it
    node.status = None
    check("node down: nothing stopped", pool.check_stalled(t + 5000) == [])
    node.status = {"top_block_height": 1001}
    check("node back: stall counted from then", pool.check_stalled(t + 5100) == [])
    sync.status = {"top_block_height": 950, "lower_level_error": ""}
    r = pool.check_stalled(t + 5000 + 601)
    check("stuck walletd stopped after the stall time", r == ["stuck"])
    check("its process was terminated", not procs["stuck"].alive and "stuck" not in pool._procs)
    check("walletd in step with the node kept", procs["main"].alive)
    check("walletd still catching up (height moves) kept", procs["sync"].alive)
    # a walletd that does not answer at all while behind counts as stuck too
    sync.status = {"top_block_height": 1000, "lower_level_error": ""}  # caught up
    dead = Fake(None)
    procs["dead"] = FakeProc()
    pool._procs["dead"] = [procs["dead"], dead.url, 0]
    pool.check_stalled(t + 6000)
    check("unanswering walletd stopped after the stall time", pool.check_stalled(t + 6601) == ["dead"])
    check("restart counter", pool.restarts == 2)
    shutil.rmtree(tmp, ignore_errors=True)


def part2(exe):
    tmp = tempfile.mkdtemp()
    bindir = os.path.dirname(exe)
    # a wallet of its own (random keys), walletd pointed at a node that does not answer
    pool = W.WalletdPool(bindir=bindir, datadir=tmp, net="main", node="127.0.0.1:1", log=log)
    wfile, wdata = pool._paths("main")
    os.makedirs(wdata, exist_ok=True)
    r = subprocess.run([exe, "--net=main", "--wallet-file=" + wfile, "--data-folder=" + wdata, "--create-wallet", "--wallet-type=legacy"],
                       input="pw\npw\n", capture_output=True, text=True, timeout=120)
    check("wallet created", os.path.exists(wfile))
    # the watchdog asks the real node for the top block
    pool._node_url = os.environ.get("BCN_NODE", "https://node.bytecoin.community:443")
    pool.stall_seconds = 5
    url = pool.url("main", "pw")
    p1 = pool._procs["main"][0]
    check("walletd started", p1.poll() is None)
    pool.check_stalled()
    time.sleep(6)
    stopped = pool.check_stalled()
    check("real walletd behind the node stopped", stopped == ["main"])
    try:
        p1.wait(20)
    except subprocess.TimeoutExpired:
        pass
    check("its process exited", p1.poll() is not None)
    url2 = pool.url("main", "pw")
    p2 = pool._procs["main"][0]
    check("next call started a new walletd", p2 is not p1 and p2.poll() is None)
    check("it answers", "top_block_height" in W.json_rpc(url2, "get_status", timeout=10))
    pool.stop_all()
    shutil.rmtree(tmp, ignore_errors=True)


part1()
if os.environ.get("WALLETD"):
    part2(os.environ["WALLETD"])
print("ALL OK" if ok else "SOME FAILED")
sys.exit(0 if ok else 1)
