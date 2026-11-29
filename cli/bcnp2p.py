#!/usr/bin/env python3
"""bcn-p2p console prototype: BCN <-> other crypto, 2-of-3 escrow with an elected arbitrator (mode B).

Offers: Nostr kind 38383 (NIP-69 style). Trade messages: NIP-59 gift wraps (NIP-44), one Nostr key per trade.
BCN side: walletd with the escrow wallet type + bcn-escrow tool (bcn-p2p/walletd-escrow).
TEST VERSION: not reviewed by a cryptographer, testnet only. Python 3.8+, stdlib only.

  bcnp2p.py -d DIR init --name N --relay ws://.. --walletd http://127.0.0.1:PORT --node 127.0.0.1:9081 --bin DIR
  bcnp2p.py -d DIR whoami                       nostr + escrow public keys (for the arbiter list)
  bcnp2p.py -d DIR offer --side sell --amount 1000 --coin BTC --total 0.0125 [--xaddr ADDR]
  bcnp2p.py -d DIR offers                       open offers on the relays
  bcnp2p.py -d DIR take OFFER [--xaddr ADDR]    (--xaddr when you sell BCN)
  bcnp2p.py -d DIR sync [--watch SECONDS]       fetch messages, run the automatic protocol steps
  bcnp2p.py -d DIR status
  bcnp2p.py -d DIR deposit OFFER                seller: lock BCN in escrow
  bcnp2p.py -d DIR paid OFFER --xtxid TXID      buyer: coin X sent
  bcnp2p.py -d DIR release OFFER                seller: coin X received, give buyer the key share
  bcnp2p.py -d DIR cancel OFFER                 buyer: give up, seller can take BCN back
  bcnp2p.py -d DIR dispute OFFER --reason TEXT  either party: ask the arbitrator
  bcnp2p.py -d DIR resolve TRADE seller|buyer   arbitrator: give the winner the missing share
  bcnp2p.py -d DIR claim OFFER                  winner: rebuild the escrow key, sweep BCN to own wallet
  bcnp2p.py -d DIR chat OFFER TEXT
"""
import argparse, decimal, glob, hashlib, json, os, re, socket, subprocess, sys, time, urllib.error, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nostr

K_OFFER, K_MSG, K_CHAT = 38383, 4383, 14   # K_MSG: provisional rumor kind for protocol messages
APP = "bcn-p2p"
# recommended coins: confirmations the seller waits for (others allowed, marked "other")
# GRAM = former Toncoin (TON), renamed 15.06.2026; the network is still TON
COINS = {"BTC": 3, "LTC": 6, "XMR": 10, "ETH": 12, "USDT-TRC20": 20, "USDT-TON": 10, "GRAM": 10}
ATOMIC = 10**8
ANONYMITY = 3


# ---------------------------------------------------------------- storage
def write_json(p, obj, **kw):
    """Whole on disk, then swapped in: a power cut leaves the old file or the new one, never an empty one (config.json holds
    the keys; before 26.11.2026 it and seen.json were written in place)."""
    with open(p + ".tmp", "w") as f:
        json.dump(obj, f, **kw); f.flush(); os.fsync(f.fileno())
    os.replace(p + ".tmp", p)


class Ctx:
    def __init__(self, d):
        self.d = os.path.abspath(d)
        self.cfg_path = os.path.join(self.d, "config.json")
        self.cfg = json.load(open(self.cfg_path)) if os.path.exists(self.cfg_path) else None

    def save_cfg(self):
        os.makedirs(self.d, exist_ok=True)
        write_json(self.cfg_path, self.cfg, indent=1)

    def tpath(self, key): return os.path.join(self.d, "trades", key + ".json")

    def trades(self):
        return [json.load(open(p)) for p in sorted(glob.glob(os.path.join(self.d, "trades", "*.json")))]

    def load(self, ref):
        hits = [p for p in glob.glob(os.path.join(self.d, "trades", "*.json")) if os.path.basename(p).startswith(ref)]
        if len(hits) != 1: die("no single trade matches %r" % ref)
        return json.load(open(hits[0]))

    def save(self, t):
        os.makedirs(os.path.join(self.d, "trades"), exist_ok=True)
        p = self.tpath(t["key"])
        with open(p + ".tmp", "w") as f:   # on disk in full before the swap: a power loss leaves the old or the new file
            json.dump(t, f, indent=1); f.flush(); os.fsync(f.fileno())
        os.replace(p + ".tmp", p)

    def arbiters(self):
        return json.load(open(self.cfg["arbiters"])) if self.cfg.get("arbiters") else []


def die(msg):
    print("error:", msg)
    sys.exit(1)


def log(t, msg):
    t.setdefault("log", []).append("%s %s" % (time.strftime("%H:%M:%S"), msg))
    print("  [%s] %s" % (t["key"][:8], msg))


# ---------------------------------------------------------------- BCN side
def esc(ctx, *args):
    r = subprocess.run([os.path.join(ctx.cfg["bin"], "bcn-escrow")] + list(args), capture_output=True, text=True)
    out = json.loads(r.stdout.strip().splitlines()[-1])
    if "error" in out: raise RuntimeError("bcn-escrow %s: %s" % (args[0], out["error"]))
    return out


def rpc(url, method, params=None, timeout=120):
    req = urllib.request.Request(url.rstrip("/") + "/json_rpc", headers={"Content-Type": "application/json"},
                                 data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=timeout).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]


def node_height(ctx): return rpc("http://" + ctx.cfg["node"], "get_status")["top_block_height"]


def free_port():
    s = socket.socket(); s.bind(("127.0.0.1", 0)); p = s.getsockname()[1]; s.close(); return p


def die_with_parent():
    """Linux: the child gets SIGKILL when this program dies, even by kill -9 (elsewhere: nothing)."""
    try:
        import ctypes, signal
        ctypes.CDLL("libc.so.6", use_errno=True).prctl(1, signal.SIGKILL)   # PR_SET_PDEATHSIG
    except (OSError, AttributeError):
        pass


class EscrowWallet:
    """walletd on an escrow wallet file (view-only or full), started for one operation."""

    def __init__(self, ctx, t, kind, import_line):
        self.ctx, wdir = ctx, os.path.join(ctx.d, "wallets", t["key"])
        os.makedirs(wdir, exist_ok=True)
        self.file, self.data = os.path.join(wdir, kind + ".wallet"), os.path.join(wdir, "wd-" + kind)
        os.makedirs(self.data, exist_ok=True)
        self.pw = t.setdefault("wallet_pw", os.urandom(8).hex())
        self.base = [os.path.join(ctx.cfg["bin"], "walletd"), "--net=" + ctx.cfg["net"], "--wallet-file=" + self.file,
                     "--data-folder=" + self.data]
        if not os.path.exists(self.file):
            # the escrow address is new for this trade: scan from its start minus a day, not from genesis
            created = int(t.get("created", 0))
            # a clock found ahead of the network made "created" late: scan from that much earlier
            ts = ["--creation-timestamp=%d" % (created - 86400 - max(0, CLOCK_SKEW[0]))] if created > 86400 else []
            r = subprocess.run(self.base + ["--create-wallet", "--wallet-type=escrow", "--import-keys"] + ts,
                               input="%s\n%s\n%s\n" % (import_line, self.pw, self.pw), capture_output=True, text=True)
            if not os.path.exists(self.file): raise RuntimeError("walletd create: " + (r.stdout + r.stderr)[-300:])

    def __enter__(self):
        # a walletd left running by a killed run holds the wallet file: every later start would fail ("walletd exited")
        self.pidf = os.path.join(self.data, "walletd.pid")
        try:
            pid, start = open(self.pidf).read().split()
            with open("/proc/%s/stat" % pid) as f: same = f.read().rsplit(")", 1)[1].split()[19] == start
            with open("/proc/%s/cmdline" % pid, "rb") as f: same = same and (b"--wallet-file=" + self.file.encode()) in f.read()
            if same: os.kill(int(pid), 9); time.sleep(1)
        except (OSError, ValueError, IndexError): pass
        port = free_port()
        self.url = "http://127.0.0.1:%d" % port
        self.p = subprocess.Popen(self.base + ["--bytecoind-remote-address=" + self.ctx.cfg["node"],
                                               "--walletd-bind-address=127.0.0.1:%d" % port],
                                  stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, text=True,
                                  preexec_fn=die_with_parent)
        try:
            with open("/proc/%d/stat" % self.p.pid) as f: start = f.read().rsplit(")", 1)[1].split()[19]
            with open(self.pidf, "w") as f: f.write("%d %s" % (self.p.pid, start))
        except (OSError, IndexError): pass
        self.p.stdin.write(self.pw + "\n\n"); self.p.stdin.close()
        # at most 5 minutes in all: a node that accepts and never answers made each question wait 120 s, 180 times
        end, top, asked = time.time() + 300, -1, 0
        while time.time() < end:
            if time.time() - asked >= 15:
                asked = time.time()
                try: top = rpc("http://" + self.ctx.cfg["node"], "get_status", timeout=20)["top_block_height"]
                except (OSError, RuntimeError, ValueError): pass
            try:
                if top >= 0 and rpc(self.url, "get_status", timeout=10)["top_block_height"] >= top: return self
            except (OSError, RuntimeError, ValueError): pass
            if self.p.poll() is not None: raise RuntimeError("walletd exited")
            time.sleep(1)
        self.p.kill()   # __exit__ is not called when __enter__ fails: do not leave it holding the wallet file
        raise RuntimeError("walletd did not sync")

    def __exit__(self, *a):
        self.p.terminate()
        try: self.p.wait(10)
        except subprocess.TimeoutExpired: self.p.kill()
        try: os.remove(self.pidf)
        except OSError: pass

    def balance(self):
        b = rpc(self.url, "get_balance")
        return b["spendable"], b.get("locked_or_unconfirmed", 0)


# ---------------------------------------------------------------- Nostr side
def relays(ctx): return ctx.cfg["relays"]


def send(ctx, t, to_pk, msg, sk=None):
    msg = dict(msg, offer=t.get("offer_id"), trade=t.get("trade_id"))
    ev = nostr.gift_wrap(sk or t["nostr_sk"], to_pk, K_MSG, json.dumps(msg), tags=[["p", to_pk]])
    if not nostr.publish(relays(ctx), ev): raise RuntimeError("no relay accepted the message")


# For messages about something already done (coins sent, share given): the trade is saved first, and a message no
# relay accepted waits in the trade ("outbox") and goes out at a later sync, in order. Same as the GUI engine.
def send_q(ctx, t, to_pk, msg):
    ctx.save(t)
    box = t.get("outbox") or []
    try:
        if box: raise RuntimeError("earlier messages wait")
        send(ctx, t, to_pk, msg)
        sent(t, to_pk, json.dumps(dict(msg, offer=t.get("offer_id"), trade=t.get("trade_id")))); ctx.save(t)
    except Exception as e:
        box.append({"to": to_pk, "msg": json.dumps(dict(msg, offer=t.get("offer_id"), trade=t.get("trade_id")))})
        t["outbox"] = box
        log(t, "message '%s' not delivered yet (%s), will be sent later" % (msg.get("t"), e)); ctx.save(t)


def flush(ctx, t):
    box = t.get("outbox") or []
    while box:
        ev = nostr.gift_wrap(t["nostr_sk"], box[0]["to"], K_MSG, box[0]["msg"], tags=[["p", box[0]["to"]]])
        try: ok = nostr.publish(relays(ctx), ev)
        except Exception: ok = False
        if not ok: break
        log(t, "waiting message delivered"); sent(t, box[0]["to"], box[0]["msg"]); box.pop(0)
    if box: t["outbox"] = box
    else: t.pop("outbox", None)
    ctx.save(t)


# The last message to each party is kept ("sent"); relays keep events for days, not for ever (the stand: 7), so while
# the trade is open it is published again every 3 days. A repeat is ignored by the receiver (MSG_RULES). As the GUI.
def sent(t, to_pk, msg_json):
    t.setdefault("sent", {})[to_pk] = {"msg": msg_json, "at": int(time.time())}


def repeat(ctx, t):
    if not t.get("sent") or t.get("outbox") or t["state"] in FINAL_STATES: return
    changed = False
    for pk, e in t["sent"].items():
        if time.time() - e.get("at", 0) < 3 * 86400: continue
        ev = nostr.gift_wrap(t["nostr_sk"], pk, K_MSG, e["msg"], tags=[["p", pk]])
        try: ok = nostr.publish(relays(ctx), ev)
        except Exception: ok = False
        if not ok: continue
        e["at"] = int(time.time()); changed = True
        log(t, "no answer for 3 days: message '%s' published again" % json.loads(e["msg"]).get("t"))
    if changed: ctx.save(t)


def query_all(rels, flt, page_min=100, pages=20):
    """Relays cut an answer at their own limit (many public ones: 500), newest first: read page by page back in time."""
    seen, until = {}, None
    for _ in range(pages):
        f = dict(flt)
        if until is not None: f["until"] = until
        r = nostr.query(rels, [f])
        fresh = [e for e in r if e["id"] not in seen]
        for e in fresh: seen[e["id"]] = e
        if len(r) < page_min or not fresh: break
        until = min(e["created_at"] for e in r)   # inclusive: events of the same second are not skipped
    return sorted(seen.values(), key=lambda e: e["created_at"])


CLOCK_SKEW = [0]


def check_clock(ctx):
    """This computer's clock minus the network's: the node's HTTP Date header, else the newest block when it is certain
    (a block cannot come from the future; a chain does not stand still for 6 hours). 0 = unknown."""
    try:
        node = ctx.cfg["node"]; url = (node if "://" in node else "http://" + node).rstrip("/") + "/json_rpc"
        req = urllib.request.Request(url, headers={"Content-Type": "application/json"},
                                     data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": "get_status", "params": {}}).encode())
        with urllib.request.urlopen(req, timeout=20) as r:
            body, date = json.loads(r.read()), r.headers.get("Date")
        now = time.time()
        if date:
            import email.utils
            CLOCK_SKEW[0] = int(now - email.utils.parsedate_to_datetime(date).timestamp())
        else:
            bt = body.get("result", {}).get("top_block_timestamp", 0)
            CLOCK_SKEW[0] = int(now - bt) if bt and (now - bt < -600 or now - bt > 6 * 3600) else 0
    except (OSError, ValueError, KeyError, TypeError):
        pass
    return CLOCK_SKEW[0]


def need_clock(ctx):
    """Publishing with a clock more than 15 min off fails or misleads (relays refuse "future" events; an offer of a
    clock behind by a day looks expired): stop with the reason."""
    s = check_clock(ctx)
    if abs(s) > 900:
        die("this computer's clock is %d s %s the network's: fix the time (relays refuse such records)" % (abs(s), "ahead of" if s > 0 else "behind"))


# ---------------------------------------------------------------- trade protocols (SPEC §6.1)
# The protocol is a property of the offer (tags "proto" and "pv"). An offer without them
# is escrow v1 (clients before 22.11.2026). "swap" (atomic swap via BasicSwap) is known
# but not available yet: such offers are listed, not taken.
PROTOCOLS = {
    "escrow": {"versions": (1, 2), "current": 2, "available": True},
    "swap": {"versions": (1,), "current": 1, "available": False},
}


def as_pv(v):
    try:
        return int(v)
    except (TypeError, ValueError):
        return -1  # never a supported version


def offer_proto(o):
    """(proto, pv) of an offer's tag dict or a message; defaults: escrow v1."""
    return o.get("proto", "escrow"), as_pv(o.get("pv", 1))


def protocol_supported(proto, pv):
    p = PROTOCOLS.get(proto)
    return bool(p and p["available"] and pv in p["versions"])


def trade_id_of(offer_id, nonce_m, nonce_t, proto="escrow", pv=1):
    if proto == "escrow" and pv == 1:  # unchanged, so v1 offers stay compatible
        return hashlib.sha256(("bcn-p2p-trade-v1|%s|%s|%s" % (offer_id, nonce_m, nonce_t)).encode()).hexdigest()
    # v2 binds the protocol and its version: a trade id of one protocol is never valid in another
    return hashlib.sha256(("bcn-p2p-trade-v2|%s|%d|%s|%s|%s" % (proto, pv, offer_id, nonce_m, nonce_t)).encode()).hexdigest()


def trade_proto(t):
    return t.get("proto", "escrow"), int(t.get("pv", 1))


def view_seed_of(trade_id):
    return hashlib.sha256(b"bcn-p2p-view-seed-v1" + bytes.fromhex(trade_id)).hexdigest()


def pick_arbiter(arbs, trade_id):
    """Deterministic: neither side can choose (trade_id mixes the maker's committed nonce and the taker's nonce)."""
    if not arbs: die("arbiter list is empty")
    return arbs[int(trade_id, 16) % len(arbs)]


def offer_tags(ev): return {t[0]: t[1] for t in ev["tags"] if len(t) > 1}


# ---------------------------------------------------------------- protocol engine
def role_names(t):  # my letter, peer letter
    return ("S", "B") if t["side"] == "seller" else ("B", "S")


def compute_my_shares(ctx, t):
    me, peer = role_names(t)
    tid, sk = t["trade_id"], t["esc_sk"]
    t["shares"] = {"SB": esc(ctx, "share", tid, sk, t["peer_esc"])}
    t["shares"][me + "A"] = esc(ctx, "share", tid, sk, t["arb"]["escrow"])


def on_trade_id(ctx, t):
    proto, pv = trade_proto(t)
    t["trade_id"] = trade_id_of(t["offer_id"], t["nonce_m"], t["nonce_t"], proto, pv)
    t["arb"] = pick_arbiter(ctx.arbiters(), t["trade_id"])
    compute_my_shares(ctx, t)
    s_esc, b_esc = (t["esc_pub"], t["peer_esc"]) if t["side"] == "seller" else (t["peer_esc"], t["esc_pub"])
    send(ctx, t, t["arb"]["nostr"], {"t": "arb_setup", "nonce_m": t["nonce_m"], "nonce_t": t["nonce_t"],
                                     "proto": proto, "pv": pv, "side": t["side"],
                                     "seller_esc": s_esc, "buyer_esc": b_esc, "amount": t["amount"], "coin": t["coin"]})
    t["state"] = "TAKEN"
    log(t, "trade %s, arbitrator %s; asked arbitrator for share commitments" % (t["trade_id"][:12], t["arb"]["name"]))


SETUP_TIMEOUT = 3600
RECHECK = int(os.environ.get("BCNP2P_RECHECK_SEC", "600"))
SETUP_WAITS = {"TAKING": "the maker did not answer the take", "TAKEN": "the arbitrator did not answer",
               "KEYS": "the counterparty stopped answering while the escrow key was made"}


def advance(ctx, t):
    """Run every automatic step that is possible now. Idempotent."""
    # before the deposit nothing is locked: a trade that waits in vain for an answer is ended after an hour
    # (before 28.11.2026 an arbitrator that never answered left it waiting for ever); same rule as the GUI engine
    wait = SETUP_WAITS.get(t.get("state"))
    if wait:
        if t.get("wait_state") != t["state"]: t["wait_state"], t["wait_since"] = t["state"], int(time.time())
        elif time.time() - t["wait_since"] > SETUP_TIMEOUT:
            t["state"] = "ABORTED"; log(t, "ABORT: %s in %d min; no coins were locked, nothing is lost" % (wait, SETUP_TIMEOUT // 60)); return
    me, peer = role_names(t)
    if t.get("state") == "TAKEN" and t.get("arb_commit") and "sH" not in t:
        mine = me + "A"
        if t["arb_commit"][mine] != t["shares"][mine]["commitment"]:
            t["state"] = "ABORTED"; log(t, "ABORT: arbitrator commitment for %s does not match mine" % mine); return
        # kept only after p1 went out: a p1 no relay took used to leave sH saved and this step never ran again
        sH = esc(ctx, "sum-points", t["shares"]["SB"]["commitment"], t["arb_commit"]["SA"], t["arb_commit"]["BA"])["point"]
        vs = view_seed_of(t["trade_id"])
        addr = esc(ctx, "address", ctx.cfg["net"], vs, sH)["address"]
        nonce = esc(ctx, "proof-nonce")
        send(ctx, t, t["peer_pk"], {"t": "p1", "commit": nonce["commit"], "sH": sH})
        t.update(sH=sH, view_seed=vs, address=addr, nonce=nonce)
        t["state"] = "KEYS"
        log(t, "escrow address %s; proof round 1 sent" % t["address"])
    if t.get("state") == "KEYS" and t.get("peer_p1") and not t.get("sent_p2"):
        if t["peer_p1"]["sH"] != t["sH"]:
            t["state"] = "ABORTED"; log(t, "ABORT: peer computed a different escrow key sH"); return
        send(ctx, t, t["peer_pk"], {"t": "p2", "R": t["nonce"]["R"]}); t["sent_p2"] = True
    if t.get("state") == "KEYS" and t.get("sent_p2") and t.get("peer_p2") and not t.get("sent_p3"):
        if not esc(ctx, "proof-check-commit", t["peer_p2"]["R"], t["peer_p1"]["commit"])["valid"]:
            t["state"] = "ABORTED"; log(t, "ABORT: peer nonce does not match its commitment"); return
        R = {me: t["nonce"]["R"], peer: t["peer_p2"]["R"]}
        t["c"] = esc(ctx, "proof-challenge", t["sH"], R["S"], R["B"])["c"]
        x = (esc(ctx, "sum-secrets", t["shares"]["SB"]["share"], t["shares"]["SA"]["share"])["secret"]
             if me == "S" else t["shares"]["BA"]["share"])
        t["my_r"] = esc(ctx, "proof-respond", t["c"], t["nonce"]["k"], x)["r"]
        send(ctx, t, t["peer_pk"], {"t": "p3", "r": t["my_r"]}); t["sent_p3"] = True
    if t.get("state") == "KEYS" and t.get("sent_p3") and t.get("peer_p3"):
        r = subprocess.run([os.path.join(ctx.cfg["bin"], "bcn-escrow"), "proof-combine", t["sH"], t["c"], t["my_r"],
                            t["peer_p3"]["r"]], capture_output=True, text=True)
        pr = json.loads(r.stdout.strip().splitlines()[-1])
        if not pr.get("valid"):
            t["state"] = "ABORTED"; log(t, "ABORT: joint proof of sH is invalid"); return
        t["view_line"] = esc(ctx, "import-view", t["view_seed"], t["sH"], pr["proof"])["import"]
        t["state"] = "READY"
        log(t, "escrow key ready (joint proof valid)" + ("; next: deposit" if me == "S" else "; waiting for seller's deposit"))
    # a confirmed deposit can still vanish (chain reorganisation, a double spend by the seller): while the buyer has
    # not got the BCN, the escrow is looked at again every 10 min (same rule as the GUI engine)
    if t.get("state") in ("FUNDED", "PAID") and me == "B" and time.time() - t.get("escrow_checked", 0) > RECHECK:
        with EscrowWallet(ctx, t, "view", t["view_line"]) as w:
            spend, pend = w.balance()
        t["escrow_checked"] = int(time.time())
        if spend + pend < int(decimal.Decimal(t["amount"]) * ATOMIC):
            if t["state"] == "FUNDED":
                t["state"] = "LOCKED"; t["deposit_vanished"] = int(time.time()); log(t, "WARNING: the deposit is no longer in the chain (reorganisation or double spend): do NOT pay")
            elif not t.get("escrow_lost"):
                t["escrow_lost"] = True; log(t, "WARNING: the deposit vanished from the chain after you paid: open a dispute")
    if t.get("state") == "LOCKED" and me == "B":
        with EscrowWallet(ctx, t, "view", t["view_line"]) as w:
            spend, pend = w.balance()
        need = int(decimal.Decimal(t["amount"]) * ATOMIC)
        if spend >= need:
            t["state"] = "FUNDED"
            log(t, "escrow funded: %s BCN confirmed. Next: pay %s %s to %s, then: paid --xtxid" %
                (spend / ATOMIC, t["total"], t["coin"], t["xaddr"]))
        else:
            print("  [%s] escrow deposit not confirmed yet (%s spendable, %s pending)" % (t["key"][:8], spend / ATOMIC, pend / ATOMIC))
    if t.get("state") == "CLAIMABLE" and not t.get("claim_hint"):
        t["claim_hint"] = True
        log(t, "you hold all three key shares; next: claim")


def full_secret(ctx, t):
    return esc(ctx, "sum-secrets", *[t["shares"][p]["share"] for p in ("SB", "SA", "BA")])


# Same rule as gui/src/Amounts.cs: amounts of offers are canonical ("1000.5"), no commas, spaces, signs or exponents.
COIN_DECIMALS = {"BCN": 8, "BTC": 8, "LTC": 8, "XMR": 12, "ETH": 18, "GRAM": 9, "USDT-TRC20": 6, "USDT-TON": 6}
DUST = {"BTC": decimal.Decimal("0.00000546"), "LTC": decimal.Decimal("0.0000546")}


def parse_amount(s, coin):
    if not isinstance(s, str) or not re.fullmatch(r"[0-9]{1,12}(\.[0-9]{1,18})?", s): return None
    d = decimal.Decimal(s)
    if d <= 0 or d != d.quantize(decimal.Decimal(1).scaleb(-COIN_DECIMALS.get(coin, 18)), context=decimal.Context(prec=40)): return None
    return None if coin == "BCN" and d > 184467440737 else d


def check_amounts(amount, coin, total):
    t = parse_amount(total, coin)
    if parse_amount(amount, "BCN") is None or t is None: die("bad amount or total: %s BCN, %s %s" % (amount, total, coin))
    if t < DUST.get(coin, 0): die("the total is too small to be sent: the minimum is %s %s" % (DUST[coin], coin))


# Main network, first trial version: small trades only. Each party checks its own offers and takes;
# the arbitrator ignores the arb_setup of a larger trade or one past its day's count (the parties then abort).
MAIN_MAX_BCN = decimal.Decimal(50000)
MAIN_MAX_PER_DAY = 50


def over_main_limits(ctx, amount, role_arbiter):
    if ctx.cfg["net"] != "main": return None
    a = parse_amount(amount, "BCN")
    if a is None or a > MAIN_MAX_BCN: return "at most %s BCN per trade on the main network for now" % MAIN_MAX_BCN
    since = time.time() - 86400
    n = sum(1 for t in ctx.trades() if (t["role"] == "arbiter") == role_arbiter and int(t.get("created") or 0) > since)
    if n >= MAIN_MAX_PER_DAY: return "at most %d trades in 24 hours on the main network for now" % MAIN_MAX_PER_DAY
    return None


def check_main_limits(ctx, amount):
    why = over_main_limits(ctx, amount, False)
    if why: die("over the limit: " + why)


def is_hex(s, n):
    return isinstance(s, str) and len(s) == n and all(c in "0123456789abcdef" for c in s)


def take_share(ctx, t, pair, share, who):
    # only the share this side lacks: the buyer gets SA, the seller BA; never overwrite one we hold
    if pair != ("BA" if t["side"] == "seller" else "SA") or pair in t["shares"] or not share:
        log(t, "share %s from %s is not the one we lack, ignored" % (pair, who)); return False
    t["shares"][pair] = {"share": share}
    try:
        ok = full_secret(ctx, t)["sH"] == t["sH"]
    except (RuntimeError, ValueError, IndexError):
        ok = False
    if not ok:
        del t["shares"][pair]; log(t, "share from %s does not rebuild the escrow key, ignored" % who); return False
    t["state"] = "CLAIMABLE"
    return True


def safe_handle(ctx, sk, rumor):
    # one broken message (missing field, bad share) must not stop the others: they are already marked seen
    # returns True when the network failed (no relay took the answer, walletd unreachable): the message is taken again
    # at the next sync; before, a take answered while the relay was down was lost
    try:
        handle(ctx, sk, rumor)
    except (KeyError, ValueError, TypeError, AttributeError, IndexError, RuntimeError, OSError) as e:
        net = isinstance(e, OSError) or "no relay accepted" in str(e)
        print("  message %s: %s: %s" % ("failed, will try again" if net else "ignored", type(e).__name__, e))
        return net
    return False


def handle(ctx, sk, rumor):
    try:
        m = json.loads(rumor["content"]) if rumor["kind"] == K_MSG else None
    except ValueError:
        return
    author = rumor["pubkey"]
    recs = {t["nostr_sk"]: t for t in ctx.trades() if t.get("nostr_sk")}
    if rumor["kind"] == K_CHAT:
        t = recs.get(sk)
        if t is None: return
        # the trade key of a maker is public (it signs the offer): anyone can write to it, so only the
        # counterparty's and the arbitrator's messages are shown, never a stranger's ("pay here instead")
        from_arb = author == (t.get("arb") or {}).get("nostr")
        if author != t.get("peer_pk") and not from_arb:
            log(t, "ignored a chat message from an unknown key %s…" % author[:8]); ctx.save(t); return
        t.setdefault("chat", []).append({"in": True, "text": rumor["content"], "at": int(time.time()), "arb": from_arb})
        ctx.save(t)
        print("  [chat %s%s] %s" % (t["key"][:8], " arbitrator" if from_arb else "", rumor["content"]))
        return
    if m is None: return
    typ = m.get("t")
    # ---- arbitrator (long-term key)
    if sk == ctx.cfg["nostr_sk"] and typ in ("arb_setup", "dispute"):
        return arbiter_handle(ctx, author, m)
    t = recs.get(sk)
    if t is None: return
    if typ == "take" and t["role"] == "maker":
        if t["state"] != "OFFER":
            log(t, "ignored a second take (offer already taken)"); return
        if offer_proto(m) != trade_proto(t):
            # e.g. an old client taking a v2 offer: it would derive another trade id
            log(t, "ignored a take for protocol %s v%s (offer is %s v%d)" % (offer_proto(m) + trade_proto(t)))
            ctx.save(t); return
        # check the take before answering or marking the offer taken: a broken take must not hide the offer
        if not (is_hex(m.get("nonce_t"), 64) and is_hex(m.get("esc_pub"), 64)):
            log(t, "ignored a malformed take from %s…" % author[:8]); ctx.save(t); return
        try:
            esc(ctx, "share", hashlib.sha256(t["offer_id"].encode()).hexdigest(), t["esc_sk"], m["esc_pub"])
        except (RuntimeError, ValueError, IndexError):
            log(t, "ignored a take with an invalid escrow key from %s…" % author[:8]); ctx.save(t); return
        t.update(peer_pk=author, nonce_t=m["nonce_t"], peer_esc=m["esc_pub"])
        if t["side"] == "buyer": t["xaddr"] = m.get("xaddr")
        send(ctx, t, author, {"t": "accept", "nonce_m": t["nonce_m"], "esc_pub": t["esc_pub"],
                              "xaddr": t.get("xaddr") if t["side"] == "seller" else None})
        ev = nostr.make_event(t["nostr_sk"], K_OFFER, "", [x if x[0] != "s" else ["s", "in-progress"] for x in t["offer_tags"]])
        nostr.publish(relays(ctx), ev)
        log(t, "offer taken by %s…, accepted" % author[:8])
        on_trade_id(ctx, t)
    elif not acceptable(t, typ, author, m, rumor):
        ctx.save(t); return
    elif typ == "accept" and t["role"] == "taker":
        if hashlib.sha256(bytes.fromhex(m["nonce_m"])).hexdigest() != t["nonce_m_commit"]:
            t["state"] = "ABORTED"; log(t, "ABORT: maker nonce does not match the offer's commitment"); return
        t.update(nonce_m=m["nonce_m"], peer_esc=m["esc_pub"])
        if t["side"] == "buyer": t["xaddr"] = m.get("xaddr")
        on_trade_id(ctx, t)
    elif typ == "arb_commit":
        t["arb_commit"] = {"SA": m["C_SA"], "BA": m["C_BA"]}
    elif typ in ("p1", "p2", "p3"):
        t["peer_" + typ] = m
    elif typ == "locked":
        t["state"] = "LOCKED"; t["deposit_tx"] = m["txid"]
        log(t, "seller reports deposit %s" % str(m.get("txid"))[:16])
    elif typ == "paid":
        t["state"] = "PAID"; t["xtxid"] = m["xtxid"]
        log(t, "buyer reports %s payment %s. Check it (>= %d conf), then: release" %
            (t["coin"], m["xtxid"], COINS.get(t["coin"], 0)))
    elif typ == "release":
        if take_share(ctx, t, "SA", m["share"], "seller"): log(t, "seller released the escrow")
    elif typ == "cancel":
        if take_share(ctx, t, "BA", m["share"], "buyer"): log(t, "buyer cancelled the trade; BCN can be taken back")
    elif typ == "arb_share":
        if take_share(ctx, t, m["pair"], m["share"], "arbitrator"): log(t, "arbitrator decided in your favour")
    elif typ == "resolved":
        t["state"] = "LOST"; log(t, "arbitrator decided for the other side: %s" % m.get("note", ""))
    elif typ == "dispute":
        t["state"] = "DISPUTE"; log(t, "counterparty opened a dispute: %s" % m.get("reason", ""))
    elif typ == "claimed":
        t["state"] = "CLOSED"; log(t, "counterparty swept the escrow (%s)" % str(m.get("txid", ""))[:16])
    ctx.save(t)


# Who may send each message, for which side, and in which of our states it means something.
# Everything else is ignored (and logged): a message from a stranger, the arbitrator speaking for the
# counterparty, a message of another trade, or one that would move the trade back (e.g. "paid" or
# "dispute" after we already hold all key shares, "claimed" while we wait for the arbitrator).
# Same table as MsgRules in gui/src/Engine.cs.
# A message that comes early (our side has not got there yet, e.g. the seller's "locked" in the same sync as
# the p3 that makes us READY, or after the client was offline) is kept in the trade ("deferred") and tried
# again after each sync while we are in one of its "early" states; it is never lost.
_EARLY = ("TAKING", "TAKEN", "KEYS")
MSG_RULES = {   # type: (from "peer" | "arb", our side or None, our states or None = any not final, early states)
    "accept":     ("peer", None, ("TAKING",), ()),
    "arb_commit": ("arb", None, ("TAKEN",), ("TAKING",)),
    "p1":         ("peer", None, ("TAKEN", "KEYS"), ("TAKING",)),
    "p2":         ("peer", None, ("TAKEN", "KEYS"), ("TAKING",)),
    "p3":         ("peer", None, ("TAKEN", "KEYS"), ("TAKING",)),
    "locked":     ("peer", "buyer", ("READY",), _EARLY),
    "paid":       ("peer", "seller", ("LOCKED",), ()),
    "release":    ("peer", "buyer", ("READY", "LOCKED", "FUNDED", "PAID", "DISPUTE"), _EARLY),
    "cancel":     ("peer", "seller", ("READY", "LOCKED", "PAID", "DISPUTE"), _EARLY),
    "dispute":    ("peer", None, ("READY", "LOCKED", "FUNDED", "PAID", "RELEASED"), _EARLY),
    "claimed":    ("peer", None, ("RELEASED", "CANCELLED", "LOST"), ()),
    "arb_share":  ("arb", None, None, ()),
    "resolved":   ("arb", None, ("READY", "LOCKED", "FUNDED", "PAID", "RELEASED", "DISPUTE"), _EARLY),
}
FINAL_STATES = ("DONE", "CLOSED", "ABORTED", "LOST", "CANCELLED", "RESOLVED", "EXPIRED")


def acceptable(t, typ, author, m, rumor=None):
    rule = MSG_RULES.get(typ)
    if rule is None: return False
    who, side, states, early = rule
    sender = t.get("peer_pk") if who == "peer" else (t.get("arb") or {}).get("nostr")
    why = None
    if not sender or author != sender: why = "not from the " + ("counterparty" if who == "peer" else "arbitrator")
    elif t.get("trade_id") and m.get("trade") != t["trade_id"]: why = "for another trade"
    elif side and t.get("side") != side: why = "not for the %s" % t.get("side")
    elif states and t["state"] not in states:
        if rumor is not None and t["state"] in early:
            d = t.setdefault("deferred", [])
            if len(d) < 32: d.append(rumor)
            log(t, "'%s' came early (state %s), kept for later" % (typ, t["state"]))
            return False
        why = "out of place in state %s" % t["state"]
    elif states is None and t["state"] in FINAL_STATES: why = "trade is finished"
    elif typ in ("p1", "p2", "p3", "arb_commit") and ("peer_" + typ if typ != "arb_commit" else typ) in t: why = "already received"
    if why is None: return True
    log(t, "ignored '%s' from %s…: %s" % (typ, (author or "?")[:8], why))
    return False


def arbiter_handle(ctx, author, m):
    if m["t"] == "arb_setup":
        proto, pv = offer_proto(m)
        if proto != "escrow" or not protocol_supported(proto, pv):
            print("  arb_setup for protocol %s v%s: arbitrators serve escrow trades only, ignored" % (proto, pv)); return
        tid = trade_id_of(m["offer"], m.get("nonce_m", ""), m.get("nonce_t", ""), proto, pv)
    else:
        tid = m.get("trade")
    if not tid or (m["t"] == "arb_setup" and tid != m.get("trade")): return
    path = ctx.tpath(tid)
    t = json.load(open(path)) if os.path.exists(path) else None
    if m["t"] == "arb_setup":
        me = [a for a in ctx.arbiters() if a["nostr"] == nostr.pubkey(ctx.cfg["nostr_sk"])]
        if not me or pick_arbiter(ctx.arbiters(), tid)["nostr"] != me[0]["nostr"]:
            print("  arb_setup for %s: I am not the assigned arbitrator, ignored" % tid[:8]); return
        if t is None:
            why = over_main_limits(ctx, m.get("amount"), True)
            if why:
                print("  arb_setup for %s (%s BCN): ignored, %s" % (tid[:8], m.get("amount"), why)); return
            t = {"key": tid, "role": "arbiter", "trade_id": tid, "offer_id": m["offer"], "parties": [],
                 "seller_esc": m["seller_esc"], "buyer_esc": m["buyer_esc"], "amount": m["amount"], "coin": m["coin"],
                 "state": "WATCHING", "created": int(time.time())}
            t["shares"] = {"SA": esc(ctx, "share", tid, ctx.cfg["escrow_sk"], m["seller_esc"]),
                           "BA": esc(ctx, "share", tid, ctx.cfg["escrow_sk"], m["buyer_esc"])}
            log(t, "new trade %s %s BCN for %s" % (tid[:12], m["amount"], m["coin"]))
        if (m["seller_esc"], m["buyer_esc"]) != (t["seller_esc"], t["buyer_esc"]):
            t["conflict"] = True; log(t, "WARNING: parties sent different escrow keys")
        # each party says its side once; a side already held by another key is refused, so a party
        # cannot later file a dispute in the other side's name (who gets the key share depends on it)
        side, sides = m.get("side"), t.setdefault("sides", {})
        if side is not None:
            if side not in ("seller", "buyer"): return
            other = sides.get("buyer" if side == "seller" else "seller")
            if sides.get(side, author) != author or other == author:
                t["conflict"] = True
                log(t, "WARNING: %s… claims the %s side, already taken: ignored" % (author[:8], side)); ctx.save(t); return
            sides[side] = author
        if author not in t["parties"] and len(t["parties"]) < 2: t["parties"].append(author)
        if author in t["parties"]:
            send(ctx, t, author, {"t": "arb_commit", "C_SA": t["shares"]["SA"]["commitment"],
                                  "C_BA": t["shares"]["BA"]["commitment"]}, sk=ctx.cfg["nostr_sk"])
    elif m["t"] == "dispute" and t and author in t["parties"]:
        # the side is the one this key registered with; a claimed side counts only for an old client
        # that registered none, and only if that side is still free
        sides = t.get("sides", {})
        side = next((s for s, pk in sides.items() if pk == author), None)
        if side is None:
            side = m.get("side")
            if side not in ("seller", "buyer") or sides.get(side, author) != author:
                log(t, "ignored a dispute whose side does not match the sender"); ctx.save(t); return
        t["state"] = "DISPUTE"
        t.setdefault("disputes", []).append({"from": author, "side": side, "reason": m.get("reason"),
                                             "xtxid": m.get("xtxid")})
        t.setdefault("by_side", {})[side] = author
        log(t, "DISPUTE from %s: %s (x tx: %s)" % (side, m.get("reason"), m.get("xtxid")))
    else:
        return
    ctx.save(t)


# ---------------------------------------------------------------- commands
def cmd_init(ctx, a):
    if ctx.cfg: die("already initialised: " + ctx.cfg_path)
    ctx.cfg = {"name": a.name, "nostr_sk": nostr.new_secret(), "relays": a.relay, "net": a.net, "walletd": a.walletd,
               "node": a.node, "bin": os.path.abspath(a.bin), "arbiters": os.path.abspath(a.arbiters) if a.arbiters else None}
    k = esc(ctx, "keygen")
    ctx.cfg.update(escrow_sk=k["secret"], escrow_pub=k["public"])
    ctx.save_cfg()
    cmd_whoami(ctx, a)


def cmd_whoami(ctx, a):
    print(json.dumps({"name": ctx.cfg["name"], "nostr": nostr.pubkey(ctx.cfg["nostr_sk"]), "escrow": ctx.cfg["escrow_pub"]}))


def new_trade_keys(ctx):
    k = esc(ctx, "keygen")
    return {"nostr_sk": nostr.new_secret(), "esc_sk": k["secret"], "esc_pub": k["public"], "created": int(time.time())}


def cmd_offer(ctx, a):
    need_clock(ctx)
    proto = a.proto
    if not PROTOCOLS[proto]["available"]: die("trade protocol '%s' is not available yet" % proto)
    pv = PROTOCOLS[proto]["current"]
    if a.coin not in COINS: print("note: %s is not on the recommended list; confirmations are checked by hand" % a.coin)
    check_amounts(a.amount, a.coin, a.total)
    check_main_limits(ctx, a.amount)
    if a.side == "sell" and not a.xaddr: die("--xaddr (where you receive %s) is required when you sell BCN" % a.coin)
    offer_id, nonce_m = os.urandom(16).hex(), os.urandom(32).hex()
    tags = [["d", offer_id], ["k", a.side], ["f", a.coin], ["s", "pending"], ["amt", a.amount], ["fa", a.total],
            ["pm", a.coin], ["network", ctx.cfg["net"]], ["layer", "onchain"], ["y", APP], ["z", "order"],
            ["proto", proto], ["pv", str(pv)],
            ["mc", hashlib.sha256(bytes.fromhex(nonce_m)).hexdigest()],
            ["expiration", str(int(time.time()) + 86400)]]
    t = dict(new_trade_keys(ctx), key=offer_id, offer_id=offer_id, role="maker", side="seller" if a.side == "sell" else "buyer",
             amount=a.amount, coin=a.coin, total=a.total, xaddr=a.xaddr, nonce_m=nonce_m, offer_tags=tags, state="OFFER",
             proto=proto, pv=pv)
    ev = nostr.make_event(t["nostr_sk"], K_OFFER, "", tags)
    if not nostr.publish(relays(ctx), ev):
        die("no relay accepted the offer (check the internet and this computer's clock: relays refuse events more than 15 minutes ahead)")
    ctx.save(t)
    print("offer %s: %s %s BCN for %s %s" % (offer_id, a.side, a.amount, a.total, a.coin))


def fetch_offers(ctx):
    evs = query_all(relays(ctx), {"kinds": [K_OFFER], "#y": [APP], "#network": [ctx.cfg["net"]]})
    now = time.time()
    return [e for e in evs if offer_tags(e).get("s") == "pending" and int(offer_tags(e).get("expiration", now + 1)) > now]


def cmd_offers(ctx, a):
    for e in fetch_offers(ctx):
        o = offer_tags(e)
        if parse_amount(o["amt"], "BCN") is None or parse_amount(o["fa"], o["f"]) is None: continue   # read differently by different programs
        proto, pv = offer_proto(o)
        if a.proto and proto != a.proto: continue
        mode = "%s v%s%s" % (proto, pv, "" if protocol_supported(proto, pv) else " (not supported yet)")
        print("%s  %-4s %10s BCN  for %s %s  (%s BCN per %s)  [%s]" % (o["d"], o["k"], o["amt"], o["fa"], o["f"],
              (decimal.Decimal(o["amt"]) / decimal.Decimal(o["fa"])).quantize(decimal.Decimal("0.01")), o["f"], mode))


def cmd_take(ctx, a):
    need_clock(ctx)
    evs = [e for e in fetch_offers(ctx) if offer_tags(e)["d"].startswith(a.offer)]
    if len(evs) != 1: die("offer not found (or not open)")
    e, o = evs[0], offer_tags(evs[0])
    proto, pv = offer_proto(o)
    if not protocol_supported(proto, pv): die("this offer uses trade protocol %s v%s, not supported by this client yet" % (proto, pv))
    side = "buyer" if o["k"] == "sell" else "seller"
    if side == "seller" and not a.xaddr: die("--xaddr (where you receive %s) is required when you sell BCN" % o["f"])
    check_amounts(o["amt"], o["f"], o["fa"])
    check_main_limits(ctx, o["amt"])
    t = dict(new_trade_keys(ctx), key=o["d"], offer_id=o["d"], role="taker", side=side, amount=o["amt"], coin=o["f"],
             total=o["fa"], peer_pk=e["pubkey"], nonce_m_commit=o["mc"], nonce_t=os.urandom(32).hex(),
             xaddr=a.xaddr if side == "seller" else None, state="TAKING", proto=proto, pv=pv)
    send(ctx, t, t["peer_pk"], {"t": "take", "nonce_t": t["nonce_t"], "esc_pub": t["esc_pub"], "xaddr": t["xaddr"],
                                "proto": proto, "pv": pv})
    ctx.save(t)
    print("take sent for offer %s: you %s %s BCN for %s %s" % (o["d"], "buy" if side == "buyer" else "sell", o["amt"], o["fa"], o["f"]))


def seen_set(ctx):
    p = os.path.join(ctx.d, "seen.json")
    try: return p, set(json.load(open(p))) if os.path.exists(p) else set()
    except ValueError: return p, set()   # an unreadable list only costs reading the messages again (handlers ignore repeats)


def cmd_sync(ctx, a):
    while True:
        keys = {nostr.pubkey(ctx.cfg["nostr_sk"]): ctx.cfg["nostr_sk"]}
        for t in ctx.trades():
            if t.get("outbox") and t.get("nostr_sk"): flush(ctx, t)
        # a gift wrap carries a time up to 2 days before it was sent (NIP-59): search from 2 days before the oldest
        # open trade began, so a computer that was off for days still finds every message (at most 30 days back)
        now = int(time.time()); since = now - 3 * 86400
        if now - getattr(cmd_sync, "clock_at", 0) >= 300: cmd_sync.clock_at = now; check_clock(ctx)
        for t in ctx.trades():
            # an offer nobody took in 24 hours (its "expiration" tag) is over: nobody sees it, a late take is refused
            if t["state"] == "OFFER" and t.get("created") and now > int(t["created"]) + 86400 + 600:
                t["state"] = "EXPIRED"; log(t, "offer expired: nobody took it in 24 hours"); ctx.save(t)
        for t in ctx.trades():
            if t.get("nostr_sk") and t["state"] not in ("DONE", "CLOSED", "ABORTED", "LOST", "EXPIRED"):
                keys[nostr.pubkey(t["nostr_sk"])] = t["nostr_sk"]
                if t.get("created"): since = min(since, int(t["created"]) - 2 * 86400 - 3600)
        since = max(since, now - 30 * 86400)
        p, seen = seen_set(ctx)
        evs = query_all(relays(ctx), {"kinds": [1059], "#p": list(keys), "since": since})
        rumors = []
        for ev in evs:
            if ev["id"] in seen: continue
            seen.add(ev["id"])
            sk = keys.get(nostr.tag(ev, "p"))
            try:
                rumors.append((sk, nostr.gift_unwrap(sk, ev), ev["id"]))
            except (ValueError, KeyError, TypeError):
                pass
        write_json(p, sorted(seen))
        again, held = set(), set()   # after a failure the later messages to the same key wait too: the order holds
        for sk, r, i in sorted(rumors, key=lambda x: x[1]["created_at"]):
            if sk in held or safe_handle(ctx, sk, r): again.add(i); held.add(sk)
        if again: write_json(p, sorted(seen - again))
        for t in ctx.trades():
            if t["role"] != "arbiter":
                repeat(ctx, t)
                # one trade's failure (no relay took a message, walletd away) must not stop the others; it is tried
                # again at the next sync from what is on disk
                try: advance(ctx, t); ctx.save(t)
                except (OSError, RuntimeError, ValueError, KeyError) as e: print("  [%s] error: %s" % (t["key"][:8], e))
        # messages that came early: try them again now that advance() may have moved the trade on
        for t in ctx.trades():
            d = t.pop("deferred", None)
            if not d or not t.get("nostr_sk"): continue
            ctx.save(t)
            for r in d:
                safe_handle(ctx, t["nostr_sk"], r)
        if not a.watch: break
        time.sleep(a.watch)


def cmd_status(ctx, a):
    for t in ctx.trades():
        print("%s  %-7s %-6s %-9s %s BCN / %s %s  %s" % (t["key"][:12], t["role"], t.get("side", ""), t["state"],
              t["amount"], t.get("total", "?"), t["coin"], t.get("address", "")))


def need(t, states, side=None):
    if t["state"] not in states: die("trade is %s, need %s" % (t["state"], "/".join(states)))
    if side and t["side"] != side: die("only the %s can do this" % side)


def cmd_deposit(ctx, a):
    t = ctx.load(a.offer); need(t, ["READY"], "seller")
    src = rpc(ctx.cfg["walletd"], "get_addresses")["addresses"][0]
    tx = rpc(ctx.cfg["walletd"], "create_transaction", {
        "transaction": {"transfers": [{"address": t["address"], "amount": int(decimal.Decimal(t["amount"]) * ATOMIC)}],
                        "anonymity": ANONYMITY}, "spend_addresses": [src], "change_address": src})
    # saved as locked BEFORE the coins go: a crash or a dead relay must never offer the deposit a second time
    t["deposit_tx"], t["deposit_fee"], t["state"] = tx["transaction"]["hash"], tx["transaction"].get("fee"), "LOCKED"
    ctx.save(t)
    try:
        rpc(ctx.cfg["walletd"], "send_transaction", {"binary_transaction": tx["binary_transaction"]})
    except Exception as e:
        refused = isinstance(e, RuntimeError) or (isinstance(e, urllib.error.URLError) and isinstance(e.reason, ConnectionRefusedError))
        if not refused:   # no answer: it may have been sent; stay locked, the buyer's view of the escrow decides
            log(t, "deposit %s: no answer from walletd (%s), it may or may not have been sent; check the wallet" % (t["deposit_tx"], e))
            ctx.save(t); die("no answer from walletd; the trade stays LOCKED, check the wallet before anything else")
        t.pop("deposit_tx", None); t.pop("deposit_fee", None); t["state"] = "READY"; ctx.save(t)
        die("deposit not sent: %s" % e)
    log(t, "deposited %s BCN to escrow, tx %s" % (t["amount"], t["deposit_tx"]))
    send_q(ctx, t, t["peer_pk"], {"t": "locked", "txid": t["deposit_tx"]})


def cmd_paid(ctx, a):
    t = ctx.load(a.offer); need(t, ["FUNDED"], "buyer")
    t["xtxid"], t["state"] = a.xtxid, "PAID"
    log(t, "told seller: %s sent, tx %s" % (t["coin"], a.xtxid))
    send_q(ctx, t, t["peer_pk"], {"t": "paid", "xtxid": a.xtxid})


def cmd_release(ctx, a):
    t = ctx.load(a.offer); need(t, ["PAID", "FUNDED", "LOCKED", "DISPUTE"], "seller")
    t["state"] = "RELEASED"; log(t, "released: buyer can now claim the BCN")
    send_q(ctx, t, t["peer_pk"], {"t": "release", "share": t["shares"]["SA"]["share"]})


def cmd_cancel(ctx, a):
    t = ctx.load(a.offer); need(t, ["READY", "LOCKED", "FUNDED", "DISPUTE"], "buyer")
    t["state"] = "CANCELLED"; log(t, "cancelled: seller can take the BCN back")
    send_q(ctx, t, t["peer_pk"], {"t": "cancel", "share": t["shares"]["BA"]["share"]})


def cmd_dispute(ctx, a):
    t = ctx.load(a.offer); need(t, ["LOCKED", "FUNDED", "PAID", "RELEASED"])
    msg = {"t": "dispute", "side": t["side"], "reason": a.reason, "xtxid": t.get("xtxid")}
    t["state"] = "DISPUTE"; log(t, "dispute sent to arbitrator %s" % t["arb"]["name"])
    send_q(ctx, t, t["arb"]["nostr"], msg)
    send_q(ctx, t, t["peer_pk"], msg)


def cmd_resolve(ctx, a):
    t = ctx.load(a.trade)
    if t["role"] != "arbiter": die("not an arbitrated trade")
    need(t, ["DISPUTE"])
    by = dict(t.get("by_side", {}))
    by.update(t.get("sides", {}))   # registered sides (arb_setup) win over the sides of the disputes
    if len(t["parties"]) != 2: die("trade has %d known parties" % len(t["parties"]))
    win_pk = by.get(a.winner) or None
    lose_pk = by.get("buyer" if a.winner == "seller" else "seller")
    if win_pk is None:  # only the loser complained: the winner is the other known party
        win_pk = [p for p in t["parties"] if p != lose_pk][0]
    lose_pk = lose_pk or [p for p in t["parties"] if p != win_pk][0]
    pair = "BA" if a.winner == "seller" else "SA"   # the share the winner does not have
    send(ctx, t, win_pk, {"t": "arb_share", "pair": pair, "share": t["shares"][pair]["share"]}, sk=ctx.cfg["nostr_sk"])
    send(ctx, t, lose_pk, {"t": "resolved", "winner": a.winner, "note": a.note or ""}, sk=ctx.cfg["nostr_sk"])
    t["state"], t["winner"] = "RESOLVED", a.winner
    log(t, "resolved for the %s" % a.winner); ctx.save(t)


def cmd_claim(ctx, a):
    t = ctx.load(a.offer); need(t, ["CLAIMABLE"])
    s = full_secret(ctx, t)
    if s["sH"] != t["sH"]: die("shares do not rebuild the escrow key")
    dst = rpc(ctx.cfg["walletd"], "get_addresses")["addresses"][0]
    with EscrowWallet(ctx, t, "full", esc(ctx, "import-full", t["view_seed"], s["secret"])["import"]) as w:
        spend, pend = w.balance()
        if spend == 0: die("escrow has no spendable BCN (pending %s)" % (pend / ATOMIC))
        tx = rpc(w.url, "create_transaction", {
            "transaction": {"transfers": [{"address": dst, "amount": spend}], "anonymity": ANONYMITY},
            "spend_addresses": [t["address"]], "change_address": t["address"], "subtract_fee_from_amount": True})
        rpc(w.url, "send_transaction", {"binary_transaction": tx["binary_transaction"]})
    t["claim_tx"], t["state"] = tx["transaction"]["hash"], "DONE"
    t["claim_to"], t["claim_amount"], t["claim_fee"] = dst, spend, tx["transaction"].get("fee")
    log(t, "swept %s BCN (minus fee) to %s, tx %s" % (spend / ATOMIC, dst[:12] + "…", t["claim_tx"]))
    send_q(ctx, t, t["peer_pk"], {"t": "claimed", "txid": t["claim_tx"]})


def cmd_chat(ctx, a):
    t = ctx.load(a.offer)
    nostr.publish(relays(ctx), nostr.gift_wrap(t["nostr_sk"], t["peer_pk"], K_CHAT, a.text, tags=[["p", t["peer_pk"]]]))
    print("sent")


def main():
    ap = argparse.ArgumentParser(description="bcn-p2p console prototype (TEST VERSION)")
    ap.add_argument("-d", "--dir", default=os.path.expanduser("~/.bcn-p2p"))
    sp = ap.add_subparsers(dest="cmd", required=True)
    p = sp.add_parser("init"); p.add_argument("--name", required=True); p.add_argument("--relay", action="append", required=True)
    p.add_argument("--walletd", default="http://127.0.0.1:8070"); p.add_argument("--node", default="127.0.0.1:8081")
    p.add_argument("--bin", required=True); p.add_argument("--net", default="test"); p.add_argument("--arbiters")
    sp.add_parser("whoami"); sp.add_parser("status")
    p = sp.add_parser("offers"); p.add_argument("--proto", choices=sorted(PROTOCOLS))
    p = sp.add_parser("offer"); p.add_argument("--side", choices=["sell", "buy"], required=True)
    p.add_argument("--proto", choices=sorted(PROTOCOLS), default="escrow")
    p.add_argument("--amount", required=True); p.add_argument("--coin", required=True); p.add_argument("--total", required=True)
    p.add_argument("--xaddr")
    p = sp.add_parser("take"); p.add_argument("offer"); p.add_argument("--xaddr")
    p = sp.add_parser("sync"); p.add_argument("--watch", type=float, default=0)
    for c in ("deposit", "release", "cancel", "claim"): sp.add_parser(c).add_argument("offer")
    p = sp.add_parser("paid"); p.add_argument("offer"); p.add_argument("--xtxid", required=True)
    p = sp.add_parser("dispute"); p.add_argument("offer"); p.add_argument("--reason", required=True)
    p = sp.add_parser("resolve"); p.add_argument("trade"); p.add_argument("winner", choices=["seller", "buyer"])
    p.add_argument("--note")
    p = sp.add_parser("chat"); p.add_argument("offer"); p.add_argument("text")
    a = ap.parse_args()
    ctx = Ctx(a.dir)
    if a.cmd != "init" and not ctx.cfg: die("run init first")
    globals()["cmd_" + a.cmd](ctx, a)

if __name__ == "__main__":
    main()
