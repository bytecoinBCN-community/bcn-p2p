#!/usr/bin/env python3
"""Publish a raw test offer with given trade-protocol tags (no maker behind it). TEST ONLY.
usage: pub_offer.py RELAY NET PROTO PV   (PROTO "-" = no proto/pv tags, like clients before 22.11.2026)
Prints the offer id."""
import hashlib, os, sys, time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bcnp2p, nostr  # noqa: E402

relay, net, proto, pv = sys.argv[1:5]
oid, nm = os.urandom(16).hex(), os.urandom(32).hex()
tags = [["d", oid], ["k", "sell"], ["f", "BTC"], ["s", "pending"], ["amt", "10"], ["fa", "0.001"], ["pm", "BTC"],
        ["network", net], ["layer", "onchain"], ["y", bcnp2p.APP], ["z", "order"],
        ["mc", hashlib.sha256(bytes.fromhex(nm)).hexdigest()], ["expiration", str(int(time.time()) + 3600)]]
if proto != "-":
    tags += [["proto", proto], ["pv", pv]]
if not nostr.publish([relay], nostr.make_event(nostr.new_secret(), bcnp2p.K_OFFER, "", tags)):
    sys.exit("no relay accepted the offer")
print(oid)
