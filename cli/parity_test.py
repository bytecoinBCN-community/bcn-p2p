#!/usr/bin/env python3
"""TEST ONLY, on the stand VPS. The console engine's clock check, EXPIRED offers, the 3-day repeat and paged relay reads
(same rules as the GUI engine). Needs: the stand node on 127.0.0.1:9081, the stand relay on 127.0.0.1:7447, and a
copy of the relay that cuts answers at 100 records on 127.0.0.1:7450 (started by the caller)."""
import json, os, shutil, subprocess, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nostr
good = [True]
PK = "79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798"


def check(c, w):
    print("   [%s] %s" % ("ok" if c else "FAIL", w), flush=True)
    if not c: good[0] = False


def run(d, args, shift=0):
    code = ("import sys, time, runpy; real = time.time; time.time = lambda: real() + %d; sys.argv = ['bcnp2p.py', '-d', %r] + %r; "
            "runpy.run_path(%r, run_name='__main__')" % (shift, d, args, os.path.join(HERE, "bcnp2p.py")))
    r = subprocess.run([sys.executable, "-I", "-c", code], capture_output=True, text=True, timeout=300)
    return r.stdout + r.stderr


def profile(relay):
    d = tempfile.mkdtemp(prefix="parity-"); os.makedirs(os.path.join(d, "trades"))
    json.dump({"name": "p", "nostr_sk": nostr.new_secret(), "relays": [relay], "net": "test", "walletd": "http://127.0.0.1:9",
               "node": "127.0.0.1:9081", "bin": "/opt/bcn-p2p-test/bin", "arbiters": None, "escrow_sk": "11" * 32, "escrow_pub": "22" * 32},
              open(os.path.join(d, "config.json"), "w"))
    return d


def put(d, key, state, created, **extra):
    t = dict(key=key, offer_id=key, role="maker", side="seller", state=state, amount="1000", coin="BTC", total="0.01",
             address="bcnZescrow", proto="escrow", pv=2, nostr_sk=key[:2] * 32, peer_pk=PK, trade_id="7" * 64, created=created, **extra)
    json.dump(t, open(os.path.join(d, "trades", key + ".json"), "w"))


def tr(d, key): return json.load(open(os.path.join(d, "trades", key + ".json")))


now = int(time.time())
print("=== 1. the clock against the network (newest block of the stand node)")
d = profile("ws://127.0.0.1:9")
for sh, want in ((0, "ok"), (2 * 86400, "ahead"), (-2400, "behind")):
    o = run(d, ["offer", "--side", "sell", "--amount", "1000", "--coin", "BTC", "--total", "0.01", "--xaddr", "tb1qparity"], sh)
    if want == "ok": check("clock is" not in o, "right clock: not stopped by the clock (%s)" % o.strip()[-60:])
    else: check(("clock is" in o) and (want in o), "clock %+d s: stopped, said %s (%s)" % (sh, want, o.strip()[-90:]))
print("=== 2. an own offer nobody took in 24 hours")
d = profile("ws://127.0.0.1:9")
put(d, "e1" * 16, "OFFER", now - 25 * 3600); put(d, "e2" * 16, "OFFER", now - 3600)
run(d, ["sync"])
check(tr(d, "e1" * 16)["state"] == "EXPIRED", "25 h old: EXPIRED")
check(tr(d, "e2" * 16)["state"] == "OFFER", "1 h old: still open")
print("=== 3. the other side silent for 4 days: the last message is published again (stand relay)")
d = profile("ws://127.0.0.1:7447")
msg = json.dumps({"t": "locked", "txid": "d" * 64, "offer": "f1" * 16, "trade": "7" * 64})
put(d, "f1" * 16, "LOCKED", now - 5 * 86400, sent={PK: {"msg": msg, "at": now - 4 * 86400}})
put(d, "f2" * 16, "LOCKED", now - 2 * 86400, sent={PK: {"msg": msg, "at": now - 86400}})
put(d, "f3" * 16, "DONE", now - 9 * 86400, sent={PK: {"msg": msg, "at": now - 8 * 86400}})
run(d, ["sync"])
check(any("published again" in l for l in tr(d, "f1" * 16)["log"]) and tr(d, "f1" * 16)["sent"][PK]["at"] >= now, "silent 4 days: published again")
check(not any("published again" in l for l in tr(d, "f2" * 16).get("log", [])), "silent 1 day: not yet")
check(not any("published again" in l for l in tr(d, "f3" * 16).get("log", [])), "finished: never")
print("=== 4. a relay that cuts answers at 100 records: 350 messages to one trade, 250 offers")
R = ["ws://127.0.0.1:7450"]
tsk, psk = nostr.new_secret(), nostr.new_secret(); tpk = nostr.pubkey(tsk)
n = sum(nostr.publish(R, nostr.gift_wrap(psk, tpk, 14, "load %d" % i, tags=[["p", tpk]])) for i in range(350))
m = 0
for i in range(250):
    sk = nostr.new_secret(); nm = os.urandom(32).hex()
    tags = [["d", os.urandom(16).hex()], ["k", "sell"], ["f", "BTC"], ["s", "pending"], ["amt", str(1000 + i)], ["fa", "0.01"], ["pm", "BTC"],
            ["network", "test"], ["layer", "onchain"], ["y", "bcn-p2p"], ["z", "order"], ["proto", "escrow"], ["pv", "2"],
            ["mc", __import__("hashlib").sha256(bytes.fromhex(nm)).hexdigest()], ["expiration", str(now + 3600)]]
    m += nostr.publish(R, nostr.make_event(sk, 38383, "", tags))
check(n == 350 and m == 250, "put on the relay: %d messages, %d offers" % (n, m))
d = profile("ws://127.0.0.1:7450")
put(d, "cc" * 16, "FUNDED", now - 3600); t = tr(d, "cc" * 16); t["nostr_sk"] = tsk; t["peer_pk"] = nostr.pubkey(psk)
json.dump(t, open(os.path.join(d, "trades", "cc" * 16 + ".json"), "w"))
run(d, ["sync"])
seen = len(json.load(open(os.path.join(d, "seen.json"))))
offers = len([l for l in run(d, ["offers"]).splitlines() if " sell " in l])
check(seen == 350 and offers == 250, "read %d of 350 messages, %d of 250 offers" % (seen, offers))
print("=== RESULT: " + ("ALL OK" if good[0] else "SOME CHECKS FAILED"))
