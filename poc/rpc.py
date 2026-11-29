#!/usr/bin/env python3
"""tiny JSON-RPC helper: rpc.py PORT METHOD [JSON_PARAMS]  -> prints result JSON"""
import json, sys, urllib.request
port, method = sys.argv[1], sys.argv[2]
params = json.loads(sys.argv[3]) if len(sys.argv) > 3 else {}
req = urllib.request.Request("http://127.0.0.1:%s/json_rpc" % port,
    data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params}).encode(),
    headers={"Content-Type": "application/json"})
r = json.loads(urllib.request.urlopen(req, timeout=60).read())
if "error" in r:
    print(json.dumps(r["error"]), file=sys.stderr); sys.exit(1)
print(json.dumps(r["result"]))
