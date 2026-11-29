#!/usr/bin/env python3
"""TEST ONLY. After a hard power-off: are the engine's files whole and does every logged send have its trade LOCKED?"""
import glob, json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
D = os.path.join(HERE, "data")
bad = []
sends = [l.strip().replace("bcnZescrow", "") for l in open(os.path.join(HERE, "sends.log"))] if os.path.exists(os.path.join(HERE, "sends.log")) else []
trades = {}
for p in glob.glob(os.path.join(D, "trades", "*.json")):
    try: t = json.load(open(p)); trades[t["key"]] = t
    except Exception as e: bad.append("unreadable trade %s (%d bytes): %s" % (os.path.basename(p), os.path.getsize(p), e))
for name in ("config.json", "seen.json"):
    p = os.path.join(D, name)
    if os.path.exists(p):
        try: json.load(open(p))
        except Exception as e: bad.append("unreadable %s (%d bytes): %s" % (name, os.path.getsize(p), e))
# the profile's keys must survive every cut: the first ones seen are remembered (on disk) and compared
try:
    sk = json.load(open(os.path.join(D, "config.json")))["nostr_sk"]
    idf = os.path.join(HERE, "id.txt")
    if os.path.exists(idf):
        if open(idf).read().strip() != sk: bad.append("the profile's key changed")
    else:
        with open(idf, "w") as f: f.write(sk); f.flush(); os.fsync(f.fileno())
except Exception as e: bad.append("no key: %s" % e)
for k in sends:
    t = trades.get(k)
    if t is None: bad.append("coins sent for %s, no trade file" % k[:12])
    elif t["state"] != "LOCKED" or not t.get("deposit_tx"): bad.append("coins sent for %s, trade is %s" % (k[:12], t["state"]))
if len(sends) != len(set(sends)): bad.append("a deposit was sent twice")
locked_unsent = [k for k, t in trades.items() if t["state"] == "LOCKED" and k not in set(sends)]
# the engine itself must still work on these files
r = subprocess.run([sys.executable, "-I", os.path.join(HERE, "bcnp2p.py"), "-d", D, "status"], capture_output=True, text=True, timeout=60)
if r.returncode != 0: bad.append("status fails: " + (r.stdout + r.stderr)[-300:])
r = subprocess.run([sys.executable, "-I", os.path.join(HERE, "bcnp2p.py"), "-d", D, "sync"], capture_output=True, text=True, timeout=60)
if "Traceback" in r.stdout + r.stderr or "error:" in r.stdout: bad.append("sync fails: " + (r.stdout + r.stderr)[-300:])
print(json.dumps({"trades": len(trades), "sends": len(sends), "locked_not_sent": len(locked_unsent), "bad": bad}))
