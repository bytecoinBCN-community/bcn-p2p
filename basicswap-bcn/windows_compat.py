#!/usr/bin/env python3
# BasicSwap on native Windows: fixes found in the 02.12.2026 run (bcn-p2p). Idempotent.
#   python windows_compat.py /path/to/basicswap
# - basicswap/bin/run.py registered SIGHUP unconditionally; Windows has no SIGHUP, so basicswap-run stopped
#   at start with AttributeError. Registered only where it exists.

import os
import sys

FIXES = [
    (
        "basicswap/bin/run.py",
        "        signal.signal(signal.SIGHUP, signal_handler)\n",
        "        if hasattr(signal, \"SIGHUP\"):  # not on Windows\n"
        "            signal.signal(signal.SIGHUP, signal_handler)\n",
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
