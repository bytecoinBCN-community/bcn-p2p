#!/usr/bin/env python3
"""walletd --creation-timestamp test on 166. TEST ONLY.
Part A (mainnet node 127.0.0.1:8081, view-only random keys, no funds): how far a fresh
imported wallet syncs in N seconds, old vs patched walletd, with and without a creation time.
Part B (testnet, guitest infra): a legacy wallet created with ts=now still sees funds sent after.
usage: ts_test.py OLD_BIN NEW_BIN WORKDIR [A|B|AB]
"""
import json, os, shutil, subprocess, sys, time, urllib.request, secrets

OLD, NEW, W = sys.argv[1], sys.argv[2], sys.argv[3]
PARTS = sys.argv[4] if len(sys.argv) > 4 else "AB"
SYNC_SECONDS = 90


def rpc(url, method, params=None):
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}).encode()
    req = urllib.request.Request(url + "/json_rpc", body, {"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=10) as r:
        return json.loads(r.read())["result"]


def keygen(binp):
    return json.loads(subprocess.run([binp + "/bcn-escrow", "keygen"], capture_output=True, text=True).stdout)


def start_walletd(binp, net, node, wfile, data, port, create_line=None, ts=None, launch=False, wtype="legacy"):
    args = [binp + "/walletd", "--net=" + net, "--wallet-file=" + wfile, "--data-folder=" + data,
            "--bytecoind-remote-address=" + node, "--walletd-bind-address=127.0.0.1:%d" % port]
    stdin = "x\n\n"
    os.makedirs(data, exist_ok=True)
    if create_line is not None:
        args += ["--create-wallet", "--wallet-type=" + wtype, "--import-keys"]
        if ts is not None:
            args.append("--creation-timestamp=%d" % ts)
        stdin = create_line + "\nx\nx\n\n\n"
        if launch:
            args.append("--launch-after-command")
        else:  # create only, then a normal start
            r = subprocess.run(args, input=stdin, capture_output=True, text=True, timeout=60)
            if r.returncode != 0:
                raise RuntimeError("create failed: " + r.stdout[-400:] + r.stderr[-400:])
            args = [a for a in args if a not in ("--create-wallet", "--import-keys") and not a.startswith(
                ("--wallet-type", "--creation-timestamp"))]
            stdin = "x\n\n"
    log = open(data + ".log", "w")
    p = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=log, stderr=subprocess.STDOUT, text=True)
    p.stdin.write(stdin); p.stdin.flush()
    return p


def wallet_height(port):
    try:
        return rpc("http://127.0.0.1:%d" % port, "get_status")["top_block_height"]
    except Exception:
        return None


def part_a():
    node = "127.0.0.1:8081"
    tip = rpc("http://" + node, "get_status")["top_block_height"]
    now = int(time.time())
    print("A: mainnet node tip", tip)
    sp, vw = keygen(NEW), keygen(NEW)
    view_only = sp["public"] + vw["public"] + "0" * 64 + vw["secret"]
    cases = [  # name, bin, ts, launch-after-command
        ("old  no-ts        create+run   ", OLD, None, False),
        ("old  ts=now-1d    create+run   ", OLD, now - 86400, False),
        ("old  ts=now-1d    create+launch", OLD, now - 86400, True),
        ("new  ts=now-1d    create+launch", NEW, now - 86400, True),
        ("new  ts=now-1d    create+run   ", NEW, now - 86400, False),
    ]
    port = 19810
    for i, (name, binp, ts, launch) in enumerate(cases):
        d = "%s/a%d" % (W, i); shutil.rmtree(d, ignore_errors=True); os.makedirs(d)
        try:
            p = start_walletd(binp, "main", node, d + "/w.wallet", d + "/data", port + i, view_only, ts, launch)
        except RuntimeError as ex:
            print("  %s  %s" % (name, str(ex).strip().splitlines()[-1])); continue
        t0 = time.time(); h = None; reached = None
        while time.time() - t0 < SYNC_SECONDS:
            time.sleep(5)
            h = wallet_height(port + i)
            if h is not None and h >= tip - 2:
                reached = time.time() - t0; break
        p.terminate(); p.wait(10)
        print("  %s  wallet_height=%s/%s  %s" % (name, h, tip,
              "synced in %.0fs" % reached if reached else "NOT synced in %ds" % SYNC_SECONDS))


def part_b():
    tnode = "127.0.0.1:9081"
    mh = [sys.executable, "-I", os.path.dirname(os.path.abspath(__file__)) + "/../p2p-escrow/cli/mh.py", OLD, W + "/tn"]
    print("B: testnet")
    subprocess.run(mh + ["stopall"], capture_output=True); shutil.rmtree(W + "/tn", ignore_errors=True); os.makedirs(W + "/tn")
    print("  ", subprocess.run(mh + ["node-start"], capture_output=True, text=True).stdout.strip())
    maddr = subprocess.run(mh + ["wallet-start", "miner", "9371", tnode], capture_output=True, text=True).stdout.strip()
    subprocess.run(mh + ["mine", "40", maddr, tnode], capture_output=True)
    for _ in range(60):
        b = subprocess.run(mh + ["bal", "9371"], capture_output=True, text=True).stdout.strip()
        if b and float(b) > 200: break
        time.sleep(2)
    sp, vw = keygen(NEW), keygen(NEW)
    full = sp["public"] + vw["public"] + sp["secret"] + vw["secret"]
    d = W + "/b0"; shutil.rmtree(d, ignore_errors=True); os.makedirs(d)
    p = start_walletd(NEW, "test", tnode, d + "/w.wallet", d + "/data", 19830, full, int(time.time()) - 86400, True)
    time.sleep(8)
    addr = rpc("http://127.0.0.1:19830", "get_addresses")["addresses"][0]
    print("  legacy wallet (ts=now-1d, launch) address", addr[:20] + "...")
    print("  ", subprocess.run(mh + ["send", "9371", addr, "123"], capture_output=True, text=True).stdout.strip()[:80])
    subprocess.run(mh + ["mine", "12", maddr, tnode], capture_output=True)
    bal = None
    for _ in range(30):
        time.sleep(3)
        r = rpc("http://127.0.0.1:19830", "get_balance")
        bal = (r["spendable"] + r["locked_or_unconfirmed"]) / 1e8
        if bal >= 123: break
    print("  balance after send: %s BCN -> %s" % (bal, "OK" if bal and bal >= 123 else "FAIL"))
    p.terminate(); p.wait(10)
    # restart from file: still sees it
    p = start_walletd(NEW, "test", tnode, d + "/w.wallet", d + "/data", 19831)
    time.sleep(10)
    r = rpc("http://127.0.0.1:19831", "get_balance")
    bal2 = (r["spendable"] + r["locked_or_unconfirmed"]) / 1e8
    print("  balance after restart: %s BCN -> %s" % (bal2, "OK" if bal2 >= 123 else "FAIL"))
    p.terminate(); p.wait(10)
    subprocess.run(mh + ["stopall"], capture_output=True)


os.makedirs(W, exist_ok=True)
if "A" in PARTS: part_a()
if "B" in PARTS: part_b()
