#!/usr/bin/env python3
"""Multi-host test helper (one per machine): testnet node, own walletd, mining, balances. TEST ONLY.
  mh.py BIN WORK node-start | wallet-start NAME PORT NODE | mine N ADDR NODE | addr PORT | bal PORT
                  | send PORT DST AMOUNT_BCN | height PORT | relay-start PORT | stopall
Background processes are detached; their pids go to WORK/pids."""
import json, os, subprocess, sys, time, urllib.request

BIN, W, cmd, a = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]), sys.argv[3], sys.argv[4:]
HERE = os.path.dirname(os.path.abspath(__file__))
os.makedirs(W, exist_ok=True)


def rpc(port, method, params=None):
    req = urllib.request.Request("http://127.0.0.1:%s/json_rpc" % port, headers={"Content-Type": "application/json"},
                                 data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode())
    r = json.loads(urllib.request.urlopen(req, timeout=120).read())
    if "error" in r: raise RuntimeError("%s: %s" % (method, r["error"]))
    return r["result"]


def bg(args, inp, name):
    p = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=open(os.path.join(W, name + ".log"), "w"),
                         stderr=subprocess.STDOUT, text=True, start_new_session=True)
    if inp: p.stdin.write(inp)
    p.stdin.close()
    open(os.path.join(W, "pids"), "a").write("%d\n" % p.pid)


def wait(pred, what, n=180):
    for _ in range(n):
        try:
            if pred(): return
        except (OSError, RuntimeError, ValueError): pass
        time.sleep(1)
    sys.exit("timeout: " + what)


if cmd == "node-start":
    os.makedirs(W + "/node", exist_ok=True)
    bg([BIN + "/bytecoind", "--net=test", "--data-folder=" + W + "/node", "--bytecoind-bind-address=127.0.0.1:9081",
        "--p2p-bind-address=127.0.0.1:9080", "--p2p-external-port=0"], None, "node")
    wait(lambda: rpc(9081, "get_status"), "node"); print("node up")
elif cmd == "relay-start":
    bg([sys.executable, "-I", HERE + "/relay.py", "127.0.0.1", a[0]], None, "relay"); time.sleep(1); print("relay up")
elif cmd == "wallet-start":
    name, port, node = a
    f, d = "%s/%s.wallet" % (W, name), "%s/wd-%s" % (W, name)
    os.makedirs(d, exist_ok=True)
    if not os.path.exists(f):
        mn = subprocess.run([BIN + "/walletd", "--create-mnemonic"], capture_output=True, text=True).stdout.strip().splitlines()[-1]
        subprocess.run([BIN + "/walletd", "--net=test", "--wallet-file=" + f, "--create-wallet", "--data-folder=" + d],
                       input="%s\n\nx\nx\n" % mn, capture_output=True, text=True)
    bg([BIN + "/walletd", "--net=test", "--wallet-file=" + f, "--data-folder=" + d, "--bytecoind-remote-address=" + node,
        "--walletd-bind-address=127.0.0.1:" + port], "x\n\n", "w-" + name)
    wait(lambda: rpc(port, "get_addresses"), "wallet " + name)
    print(rpc(port, "get_addresses")["addresses"][0])
elif cmd == "mine":
    subprocess.run([BIN + "/minerd", "--wallet-address=" + a[1], "--bytecoind-address=" + a[2], "--limit=" + a[0]],
                   capture_output=True); print("mined", a[0])
elif cmd == "addr":
    print(rpc(a[0], "get_addresses")["addresses"][0])
elif cmd == "height":
    print(rpc(a[0], "get_status")["top_block_height"])
elif cmd == "bal":
    b = rpc(a[0], "get_balance"); print("%.8f" % ((b["spendable"] + b.get("locked_or_unconfirmed", 0)) / 1e8))
elif cmd == "send":
    src = rpc(a[0], "get_addresses")["addresses"][0]
    tx = rpc(a[0], "create_transaction", {"transaction": {"transfers": [{"address": a[1], "amount": int(float(a[2]) * 1e8)}]},
                                          "spend_addresses": [src], "change_address": src})
    rpc(a[0], "send_transaction", {"binary_transaction": tx["binary_transaction"]}); print(tx["transaction"]["hash"])
elif cmd == "stopall":
    p = os.path.join(W, "pids")
    for pid in (open(p).read().split() if os.path.exists(p) else []):
        try: os.kill(int(pid), 15)
        except OSError: pass
    if os.path.exists(p): os.remove(p)
    print("stopped")
