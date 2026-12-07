# -*- coding: utf-8 -*-

# Bytecoin (BCN) for BasicSwap: a pool of walletd processes. bcn-p2p, TEST VERSION.
# Distributed under the MIT software license.
#
# monero-wallet-rpc keeps many wallet files behind one RPC port (open_wallet).
# Bytecoin walletd serves exactly one wallet file per process, so every wallet
# (the main swap wallet, a view-only wallet watching a coin B lock, a full
# wallet spending it) gets its own walletd process on a free local port.

import atexit
import json
import os
import shutil
import socket
import subprocess
import threading
import time
import urllib.error
import urllib.request

try:
    from basicswap.util import TemporaryError
except Exception:  # standalone use (tests without BasicSwap)
    class TemporaryError(ValueError):
        pass

MAIN = "main"
EXIT_WRONG_PASSWORD = 207  # walletd 3.5.1: "Wallet file invalid or wrong password"


class WalletPasswordError(ValueError):
    # "invalid password" in the text: BasicSwap's XMR code looks for it
    def __init__(self, name: str):
        super().__init__(f"BCN wallet {name[:12]}: invalid password")


def _free_port() -> int:
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
    s.close()
    return port


def _port_in_use(port: int) -> bool:
    s = socket.socket()
    try:
        s.settimeout(1)
        return s.connect_ex(("127.0.0.1", port)) == 0
    finally:
        s.close()


_pools = []  # every pool, so walletd processes are stopped when Python exits


@atexit.register
def _stop_all_pools():
    for p in list(_pools):
        try:
            p.stop_all()
        except Exception:
            pass


def json_rpc(url: str, method: str, params=None, timeout: int = 120):
    body = json.dumps(
        {"jsonrpc": "2.0", "id": 1, "method": method, "params": params or {}}
    ).encode()
    req = urllib.request.Request(
        url + "/json_rpc", data=body, headers={"Content-Type": "application/json"}
    )
    # The network failing (DNS "getaddrinfo failed", a dropped connection, a timeout) is temporary: as a plain error
    # BasicSwap put every swap in progress into "Error" on the first failed node call (03.12.2026: the internet was
    # down for a few hours at night, both sides' bids stopped and needed a manual edit). TemporaryError keeps them
    # going and retried; the text also carries BasicSwap's own marker "no connection to daemon".
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            rv = json.loads(r.read())
    except urllib.error.HTTPError as e:
        if e.code >= 500:
            raise TemporaryError(f"{method}: no connection to daemon (HTTP {e.code})") from e
        raise
    except (urllib.error.URLError, socket.timeout, ConnectionError, OSError) as e:
        raise TemporaryError(f"{method}: no connection to daemon ({getattr(e, 'reason', e)})") from e
    if "error" in rv:
        e = rv["error"]
        raise ValueError(f"{method}: {e.get('message', e)} (code {e.get('code')})")
    return rv["result"]


class WalletdPool:
    def __init__(
        self,
        bindir: str,
        datadir: str,
        net: str,
        node: str,
        log,
        main_port: int = 0,
        max_swap_wallets: int = 3,
    ):
        self._exe = os.path.join(bindir, "walletd" + (".exe" if os.name == "nt" else ""))
        self._dir = os.path.join(datadir, "wallets")
        self._net = net  # "main" or "test"
        self._node = node  # host:port of bytecoind
        self._log = log
        self._main_port = main_port
        self._max = max_swap_wallets
        self._procs = {}  # name -> [Popen, url, last_used]
        self._mx = threading.RLock()
        os.makedirs(self._dir, exist_ok=True)
        _pools.append(self)
        # Watchdog. walletd 3.5.1 with --bytecoind-remote-address does not come back after a long network outage:
        # its get_status keeps "lower_level_error": "CONNECTION_FAILED" and the old top block for good, while the
        # node answers again (03.12 and 04.12.2026, PC and VM, internet down 5 hours at night). Wallet calls then
        # time out (create_transaction), the swaps' BCN side stops and the UI page hangs on them. A walletd that is
        # behind the node and has not moved for STALL_SECONDS while the node answers is stopped; the next call
        # starts it again (url() has the password then). Nothing is done while the node itself does not answer.
        self._node_url = node if "://" in node else "http://" + node
        self._seen = {}  # name -> (top_block_height, monotonic time it was first seen there)
        self.stall_seconds = int(os.environ.get("BCN_WALLETD_STALL_SECONDS", "600"))
        self.watch_interval = int(os.environ.get("BCN_WALLETD_WATCH_SECONDS", "60"))
        self.restarts = 0
        if self.stall_seconds > 0:
            threading.Thread(target=self._watch, name="bcn-walletd-watchdog", daemon=True).start()

    def _watch(self):
        while True:
            time.sleep(self.watch_interval)
            try:
                self.check_stalled()
            except Exception as e:
                try:
                    self._log.debug(f"BCN walletd watchdog: {e}")
                except Exception:
                    pass

    def check_stalled(self, now: float = None) -> list:
        """One watchdog pass; returns the names of the walletd processes it stopped."""
        now = time.monotonic() if now is None else now
        try:
            node_top = json_rpc(self._node_url, "get_status", timeout=20)["top_block_height"]
        except Exception:
            # The network or the node is down: a walletd cannot catch up now, count from when it can
            self._seen = {k: (h, now) for k, (h, _) in self._seen.items()}
            return []
        with self._mx:
            running = {k: v[1] for k, v in self._procs.items() if v[0].poll() is None}
        stopped = []
        for name, url in running.items():
            try:
                st = json_rpc(url, "get_status", timeout=20)
                top, err = st["top_block_height"], st.get("lower_level_error") or ""
            except Exception as e:
                top, err = None, str(e)
            prev = self._seen.get(name)
            if top is not None and top + 2 >= node_top:
                self._seen[name] = (top, now)  # in step with the node
                continue
            if prev is None or (top is not None and top != prev[0]):
                self._seen[name] = (top if top is not None else (prev[0] if prev else None), now)
                continue
            if now - prev[1] >= self.stall_seconds:
                self._log.warning(
                    f"BCN walletd {name[:12]} stuck at block {top} for {int(now - prev[1])} s while the node is"
                    f" at {node_top} ({err or 'no error'}): restarting it")
                self.stop(name)
                self._seen.pop(name, None)
                self.restarts += 1
                stopped.append(name)
        return stopped

    def _paths(self, name: str):
        wfile = os.path.join(self._dir, name + ".wallet")
        wdata = os.path.join(self._dir, name + ".wd")
        # Windows: swap wallets are named by their 99-character address, and walletd's cache inside
        # <name>.wd/wallet_cache/<64 hex>-view-only/... went past MAX_PATH (260) under
        # %LOCALAPPDATA%\BasicSwap-BCN: walletd exited with "basic_string: construction from null"
        # (code 3) and both swaps of the 03.12.2026 test stopped. The data folder gets a short name there;
        # short paths (C:\bsx\...) keep the old name.
        if os.name == "nt" and len(wdata) + 120 > 259:
            import hashlib
            wdata = os.path.join(self._dir, "wd", hashlib.sha256(name.encode()).hexdigest()[:16])
        return wfile, wdata

    def exists(self, name: str) -> bool:
        return os.path.exists(self._paths(name)[0])

    def create(self, name: str, import_line: str, creation_ts: int, password: str):
        """Legacy wallet from imported keys (64 hex each): spend_pub, view_pub,
        spend_secret (zeros = view-only), view_secret."""
        wfile, wdata = self._paths(name)
        os.makedirs(wdata, exist_ok=True)
        args = [
            self._exe,
            "--net=" + self._net,
            "--wallet-file=" + wfile,
            "--data-folder=" + wdata,
            "--create-wallet",
            "--wallet-type=legacy",
            "--import-keys",
        ]
        if creation_ts > 0:
            # Needs walletd with the bcn-p2p 0002 patch, stock 3.5.1 refuses it.
            args.append("--creation-timestamp=%d" % creation_ts)
        r = subprocess.run(
            args,
            input=f"{import_line}\n{password}\n{password}\n",
            capture_output=True,
            text=True,
            timeout=120,
        )
        if not os.path.exists(wfile):
            raise ValueError(
                "walletd create failed: " + (r.stdout + r.stderr)[-300:].strip()
            )

    def url(self, name: str, password: str, timeout: int = 90) -> str:
        """Start walletd for an existing wallet file if needed, return its RPC url."""
        with self._mx:
            p = self._procs.get(name)
            if p is not None and p[0].poll() is None:
                p[2] = time.monotonic()
                return p[1]
            wfile, wdata = self._paths(name)
            if not os.path.exists(wfile):
                raise FileNotFoundError("No BCN wallet " + name)
            self._evict()
            port = self._main_port if (name == MAIN and self._main_port) else _free_port()
            if _port_in_use(port):
                # Another walletd (e.g. left from an earlier run) would answer
                # instead of ours, serving a different wallet.
                raise ValueError(f"BCN walletd port {port} is already in use")
            url = "http://127.0.0.1:%d" % port
            os.makedirs(wdata, exist_ok=True)
            proc = subprocess.Popen(
                [
                    self._exe,
                    "--net=" + self._net,
                    "--wallet-file=" + wfile,
                    "--data-folder=" + wdata,
                    "--bytecoind-remote-address=" + self._node,
                    "--walletd-bind-address=127.0.0.1:%d" % port,
                ],
                stdin=subprocess.PIPE,
                stdout=open(os.path.join(wdata, "walletd.log"), "a"),
                stderr=subprocess.STDOUT,
                text=True,
            )
            proc.stdin.write(password + "\n\n")  # wallet password, empty HTTP auth
            proc.stdin.close()
            t0 = time.monotonic()
            while True:
                try:
                    json_rpc(url, "get_status", timeout=5)
                    break
                except Exception:
                    if proc.poll() is not None:
                        if proc.returncode == EXIT_WRONG_PASSWORD:
                            raise WalletPasswordError(name)
                        raise ValueError(
                            f"walletd for {name} exited (code {proc.returncode}), see {wdata}/walletd.log"
                        )
                    if time.monotonic() - t0 > timeout:
                        proc.kill()
                        raise ValueError(f"walletd for {name} did not start")
                    time.sleep(0.5)
            self._procs[name] = [proc, url, time.monotonic()]
            return url

    def _evict(self):
        swap = [(v[2], k) for k, v in self._procs.items() if k != MAIN]
        while len(swap) >= self._max:
            swap.sort()
            self.stop(swap.pop(0)[1])

    def rpc(self, name: str, password: str, method: str, params=None, timeout: int = 120):
        return json_rpc(self.url(name, password), method, params, timeout)

    def wait_synced(self, name: str, password: str, node_top: int, timeout: int = 600) -> bool:
        t0 = time.monotonic()
        while time.monotonic() - t0 < timeout:
            st = self.rpc(name, password, "get_status", timeout=30)
            if st["top_block_height"] >= node_top:
                return True
            time.sleep(1)
        return False

    def stop(self, name: str):
        with self._mx:
            p = self._procs.pop(name, None)
            if p is not None and p[0].poll() is None:
                p[0].terminate()
                try:
                    p[0].wait(15)
                except subprocess.TimeoutExpired:
                    p[0].kill()

    def stop_all(self):
        with self._mx:
            for name in list(self._procs):
                self.stop(name)

    def names(self) -> list:
        return sorted(e.name[: -len(".wallet")] for e in os.scandir(self._dir)
                      if e.name.endswith(".wallet"))

    def set_password(self, name: str, old: str, new: str):
        """Re-encrypt a wallet file (walletd --set-password: old, new, new on stdin)."""
        with self._mx:
            self.stop(name)  # the file must not be open in a running walletd
            wfile, wdata = self._paths(name)
            os.makedirs(wdata, exist_ok=True)
            r = subprocess.run(
                [self._exe, "--net=" + self._net, "--wallet-file=" + wfile,
                 "--data-folder=" + wdata, "--set-password"],
                input=f"{old}\n{new}\n{new}\n", capture_output=True, text=True, timeout=120,
            )
            if r.returncode == EXIT_WRONG_PASSWORD:
                raise WalletPasswordError(name)
            if r.returncode != 0:
                raise ValueError(f"walletd --set-password for {name[:12]} failed: "
                                 + (r.stdout + r.stderr)[-200:].strip())

    def remove(self, name: str):
        """Delete a wallet file and its cache (only for swap wallets, which are re-created from keys)."""
        if name == MAIN:
            raise ValueError("The main BCN wallet is never removed")
        with self._mx:
            self.stop(name)
            wfile, wdata = self._paths(name)
            if os.path.exists(wfile):
                os.remove(wfile)
            shutil.rmtree(wdata, ignore_errors=True)
