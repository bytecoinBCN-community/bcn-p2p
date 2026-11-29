#!/usr/bin/env python3
"""ring.py TXHASH -> ring sizes of inputs (from node 9081)"""
import json, sys, urllib.request
req = urllib.request.Request("http://127.0.0.1:9081/json_rpc", headers={"Content-Type": "application/json"},
    data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": "get_raw_transaction",
                     "params": {"hash": sys.argv[1]}}).encode())
r = json.loads(urllib.request.urlopen(req).read())
if "result" not in r: sys.exit(json.dumps(r))
r = r["result"]
def find(o, key):
    if isinstance(o, dict):
        if key in o: yield o[key]
        for v in o.values(): yield from find(v, key)
    elif isinstance(o, list):
        for v in o: yield from find(v, key)
print("keys:", list(r.keys()))
print("ring sizes:", [len(x) for x in find(r, "output_indexes")])
print("fee:", list(find(r, "fee"))[:1])
