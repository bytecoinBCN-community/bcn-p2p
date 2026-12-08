#!/usr/bin/env python3
# BasicSwap on native Windows: fixes found in the 02.12.2026 run (bcn-p2p). Idempotent.
#   python windows_compat.py /path/to/basicswap
# - basicswap/bin/run.py registered SIGHUP unconditionally; Windows has no SIGHUP, so basicswap-run stopped
#   at start with AttributeError. Registered only where it exists.
# - A daemon that did not stop cleanly (BasicSwap window closed, PC switched off) leaves its RPC .cookie behind. On the
#   next start BasicSwap waits for the daemon's pid file, which the daemon writes before its new .cookie, and then reads
#   the old .cookie: every RPC call fails ("incorrect password" in the daemon's log, "Expecting value" in BasicSwap's)
#   and BasicSwap gives up after 10 minutes without opening its page (08.12.2026, Particl). startDaemon now removes a
#   .cookie in the datadir before starting the daemon: the daemon is not running there yet and writes its own.

import os
import sys

FIXES = [
    (
        "basicswap/bin/run.py",
        "        signal.signal(signal.SIGHUP, signal_handler)\n",
        "        if hasattr(signal, \"SIGHUP\"):  # not on Windows\n"
        "            signal.signal(signal.SIGHUP, signal_handler)\n",
    ),
    (
        "basicswap/bin/run.py",
        "    args = [\n        daemon_bin,\n    ]\n    add_datadir: bool = extra_config.get(\"add_datadir\", True)\n",
        "    # bcn-p2p: a .cookie left by a daemon that did not stop cleanly would be read instead of the new one\n"
        "    for sub in (\"\", \"testnet3\", \"testnet4\", \"testnet\", \"regtest\"):\n"
        "        stale_cookie = os.path.join(datadir_path, sub, \".cookie\")\n"
        "        if os.path.isfile(stale_cookie):\n"
        "            logger.info(f\"Removing stale RPC cookie {stale_cookie}\")\n"
        "            try:\n"
        "                os.remove(stale_cookie)\n"
        "            except OSError as e:\n"
        "                logger.warning(f\"Could not remove stale RPC cookie {stale_cookie}: {e}\")\n"
        "\n"
        "    args = [\n        daemon_bin,\n    ]\n    add_datadir: bool = extra_config.get(\"add_datadir\", True)\n",
    ),
]


def main(repo: str) -> int:
    for rel, old, new in FIXES:
        path = os.path.join(repo, rel)
        with open(path, encoding="utf-8") as f:
            text = f.read()
        if new in text:
            print(f"{rel}: already fixed")
            continue
        if text.count(old) != 1:
            print(f"{rel}: expected code not found, not changed")
            return 1
        with open(path, "w", encoding="utf-8", newline="") as f:
            f.write(text.replace(old, new))
        print(f"{rel}: fixed")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else "."))
