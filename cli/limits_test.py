"""Main-network trial limits (no network, no wallets): at most 50 000 BCN per trade and 50 trades in 24 hours,
for a party's own offers and takes and, separately, for the arbitrator, which ignores arb_setup past them.
    python3 -I limits_test.py      (next to bcnp2p.py and nostr.py)"""
import json, os, sys, tempfile, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bcnp2p, nostr

fails = []
def check(ok, what):
    print("   [%s] %s" % ("ok" if ok else "FAIL", what))
    if not ok: fails.append(what)

def refused(f):
    try: f(); return False
    except SystemExit: return True

d = tempfile.mkdtemp(prefix="bcnp2p-limits-")
ctx = bcnp2p.Ctx(d)
sk = nostr.new_secret()
arbs = os.path.join(d, "arbiters.json")
json.dump([{"name": "a", "nostr": nostr.pubkey(sk), "escrow": "00" * 32}], open(arbs, "w"))
ctx.cfg = {"net": "test", "nostr_sk": sk, "escrow_sk": "33" * 32, "arbiters": arbs}
os.makedirs(os.path.join(d, "trades"))

def add(n, role, age=0):
    for i in range(n):
        k = os.urandom(8).hex()
        json.dump({"key": k, "role": role, "state": "OFFER", "amount": "1", "coin": "BTC", "created": int(time.time()) - age},
                  open(ctx.tpath(k), "w"))

def clear():
    for f in os.listdir(os.path.join(d, "trades")): os.remove(os.path.join(d, "trades", f))

print("=== test network: no limits")
add(150, "maker")
check(not refused(lambda: bcnp2p.check_main_limits(ctx, "5000000")), "5 000 000 BCN and 150 trades a day are allowed on testnet")
clear()

print("=== main network: amount")
ctx.cfg["net"] = "main"
check(not refused(lambda: bcnp2p.check_main_limits(ctx, "50000")), "50 000 BCN is allowed")
check(refused(lambda: bcnp2p.check_main_limits(ctx, "50000.00000001")), "50 000.00000001 BCN is refused")
check(refused(lambda: bcnp2p.check_main_limits(ctx, "250000")), "250 000 BCN is refused")

print("=== main network: trades in 24 hours")
add(30, "maker"); add(19, "taker"); add(200, "arbiter"); add(300, "maker", age=86400 + 60)
check(not refused(lambda: bcnp2p.check_main_limits(ctx, "10")), "49 own trades today (+300 older, +200 as arbitrator): one more is allowed")
add(1, "taker")
check(refused(lambda: bcnp2p.check_main_limits(ctx, "10")), "50 own trades today: the 51st is refused")
clear()

print("=== the arbitrator")
def setup(amount):
    offer, nm, nt = os.urandom(16).hex(), os.urandom(32).hex(), os.urandom(32).hex()
    tid = bcnp2p.trade_id_of(offer, nm, nt, "escrow", 2)
    m = {"t": "arb_setup", "offer": offer, "nonce_m": nm, "nonce_t": nt, "trade": tid, "proto": "escrow", "pv": 2,
         "seller_esc": "11" * 32, "buyer_esc": "22" * 32, "amount": amount, "coin": "BTC", "side": "seller"}
    try: bcnp2p.arbiter_handle(ctx, nostr.pubkey(nostr.new_secret()), m)
    except Exception as e: print("   (stopped: %r)" % e)
    return os.path.exists(ctx.tpath(tid)), tid
created, tid = setup("50000.5")
check(not created, "arb_setup for 50 000.5 BCN is ignored (no trade made)")
add(50, "arbiter")
reached = []
bcnp2p_esc = bcnp2p.esc
bcnp2p.esc = lambda ctx_, *a: reached.append(a) or {"commitment": "c", "share": "s"}
bcnp2p.send = lambda *a, **k: None
created, tid = setup("10")
check(not created and not reached, "51st arb_setup in 24 hours is ignored")
clear(); add(50, "maker")   # the parties' own trades do not count for the arbitrator
created, tid = setup("10")
check(created and reached, "an arb_setup within the limits is served (own trades as a party do not count)")
bcnp2p.esc = bcnp2p_esc

print("=== RESULT: " + ("ALL OK" if not fails else "SOME CHECKS FAILED"))
sys.exit(1 if fails else 0)
