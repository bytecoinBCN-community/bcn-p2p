#!/usr/bin/env python3
"""Add Bytecoin (BCN) to a BasicSwap checkout. bcn-p2p, TEST VERSION.
usage: register_bcn.py BASICSWAP_REPO_DIR   (idempotent, safe to run again)
Copies basicswap/interface/bcn/ and the coin icons from next to this script,
then patches BasicSwap: coin id and params, interface, prepare, run and web UI."""
import os
import shutil
import sys

root = sys.argv[1].rstrip("/")
here = os.path.dirname(os.path.abspath(__file__))


def copy_tree():
    for rel in ("basicswap/interface/bcn", "basicswap/static/images/coins",
                "basicswap/templates", "basicswap/static/js/pages"):
        src = os.path.join(here, rel)
        dst = os.path.join(root, rel)
        os.makedirs(dst, exist_ok=True)
        for name in os.listdir(src):
            if name.endswith((".py", ".png", ".html", ".js")):
                shutil.copyfile(os.path.join(src, name), os.path.join(dst, name))
    print("copied interface/bcn, icons, BCN market template and script")


def patch(path, pairs, replace_all=False):
    p = root + "/" + path
    s = open(p).read()
    for old, new in pairs:
        if new in s:
            continue
        if old not in s:
            sys.exit(f"{path}: anchor not found: {old!r}")
        s = s.replace(old, new) if replace_all else s.replace(old, new, 1)
    open(p, "w").write(s)
    print("patched", path)


copy_tree()

# ---------------------------------------------------------------- coin, swaps
patch("basicswap/chainparams.py", [
    ("from basicswap.interface.bch.chainparams import params as bch_params\n",
     "from basicswap.interface.bch.chainparams import params as bch_params\n"
     "from basicswap.interface.bcn.chainparams import params as bcn_params\n"),
    ("    DOGE = 18\n", "    DOGE = 18\n    BCN = 19  # bcn-p2p\n"),
    ("    Coins.DOGE,\n)\nxmr_based_coins", "    Coins.DOGE,\n    Coins.BCN,\n)\nxmr_based_coins"),
    ("    Coins.WOW: wow_params,\n", "    Coins.WOW: wow_params,\n    Coins.BCN: bcn_params,\n"),
    # BCN wallets work like Monero's: ed25519 keys from the seed, one main address
    ("xmr_based_coins = (Coins.XMR, Coins.WOW)\n", "xmr_based_coins = (Coins.XMR, Coins.WOW, Coins.BCN)\n"),
])

patch("basicswap/basicswap.py", [
    ("        elif coin == Coins.WOW:\n",
     "        elif coin == Coins.BCN:\n"
     "            from .interface.bcn.bcn import BCNInterface\n\n"
     "            return BCNInterface(self.coin_clients[coin], self.chain, self)\n"
     "        elif coin == Coins.WOW:\n"),
    ("                    Coins.WOW: threadPollXMRChainState,\n",
     "                    Coins.WOW: threadPollXMRChainState,\n"
     "                    Coins.BCN: threadPollXMRChainState,\n"),
    # BCNInterface runs its own walletd processes: stop them on shutdown
    ("        self.swaps_in_progress.clear()\n        super().finalise()\n",
     "        bcn_cc = self.coin_clients.get(Coins.BCN, {})\n"
     "        if bcn_cc.get(\"interface\") is not None:\n"
     "            bcn_cc[\"interface\"].close()\n"
     "        self.swaps_in_progress.clear()\n        super().finalise()\n"),
])

# ------------------------------------------------- rate precision (upstream candidate)
# ------------------------------------------------- rate precision (upstream candidate, see rate_precision.py)
sys.path.insert(0, here)
import rate_precision  # noqa: E402

rate_precision.apply(root)

patch("basicswap/bin/prepare.py", [
    ("from basicswap.interface.pivx.core import prepare_module as pivx_prepare\n",
     "from basicswap.interface.pivx.core import prepare_module as pivx_prepare\n"
     "from basicswap.interface.bcn.core import prepare_module as bcn_prepare\n"),
    ('    "wownero": wow_prepare,\n',
     '    "wownero": wow_prepare,\n    "bytecoin": bcn_prepare,\n'),
    ('    "wownero": (\n        wow_prepare.version,\n        wow_prepare.version_tag,\n'
     '        wow_prepare.signers.keys(),\n    ),\n',
     '    "wownero": (\n        wow_prepare.version,\n        wow_prepare.version_tag,\n'
     '        wow_prepare.signers.keys(),\n    ),\n'
     '    "bytecoin": (\n        bcn_prepare.version,\n        bcn_prepare.version_tag,\n'
     '        bcn_prepare.signers.keys(),\n    ),\n'),
    ('        "wownero": wow_prepare.getConfigSegment(prepare_ctx),\n',
     '        "wownero": wow_prepare.getConfigSegment(prepare_ctx),\n'
     '        "bytecoin": bcn_prepare.getConfigSegment(prepare_ctx),\n'),
])

patch("basicswap/bin/run.py", [
    ('            if c == "decred":\n                appdata = v["datadir"]\n',
     '            if c == "bytecoin":  # bcn-p2p\n'
     '                if v["manage_daemon"] is True:\n'
     '                    from basicswap.interface.bcn.core import startBytecoind\n\n'
     '                    swap_client.log.info(f"Starting {display_name} daemon")\n'
     '                    daemons.append(startBytecoind(v, swap_client.chain, Daemon))\n'
     '                    pid = daemons[-1].handle.pid\n'
     '                    swap_client.log.info(f"Started bytecoind {pid}")\n'
     '                continue  # /bytecoin\n\n'
     '            if c == "decred":\n                appdata = v["datadir"]\n'),
])

# ------------------------------------------------------------------- web UI
patch("basicswap/http_server.py", [
    ('            coins.append((str(int(Coins.WOW)) + ",2", "Wownero Wallet"))\n',
     '            coins.append((str(int(Coins.WOW)) + ",2", "Wownero Wallet"))\n'
     '        if any(c[0] == Coins.BCN for c in coin_available):  # bcn-p2p\n'
     '            coins.append((str(int(Coins.BCN)) + ",0", "Bytecoin"))\n'
     '            coins.append((str(int(Coins.BCN)) + ",2", "Bytecoin Wallet"))\n'),
])

# Wallet page: BCN shows one main address, like Monero, and no subaddress
# (w.cid is a string; "in '6, 9'" is a substring test, so 19 is compared on its own)
patch("basicswap/templates/wallet.html", [
    ("{% if w.cid in '6, 9' %}", "{% if w.cid in '6, 9' or w.cid == '19' %}"),
    ("{% if w.cid not in '6,9' %}", "{% if w.cid not in '6,9' and w.cid != '19' %}"),
], replace_all=True)

patch("basicswap/static/js/modules/coin-manager.js", [
    ("            icon: 'Wownero.png'\n        }\n    ];",
     "            icon: 'Wownero.png'\n        },\n"
     "        {\n"
     "            symbol: 'BCN',\n"
     "            name: 'bytecoin',\n"
     "            displayName: 'Bytecoin',\n"
     "            aliases: ['bcn', 'bytecoin'],\n"
     "            priceKey: 'bytecoin',\n"
     "            historicalDays: 30,\n"
     "            icon: 'Bytecoin.png'\n"
     "        }\n    ];"),
])

patch("basicswap/static/js/modules/notification-manager.js", [
    ("      18: 'DOGE'\n    };", "      18: 'DOGE',\n      19: 'BCN'\n    };"),
    ("      18: 100000000     // DOGE - 8 decimals\n    };",
     "      18: 100000000,    // DOGE - 8 decimals\n      19: 100000000     // BCN - 8 decimals\n    };"),
])

# BCN market panel on the BCN wallet page, served by /json/bcnmarkets
patch("basicswap/js_server.py", [
    ("\nendpoints = {\n",
     "\nfrom basicswap.interface.bcn.markets import js_bcnmarkets  # noqa: E402  bcn-p2p\n\nendpoints = {\n"),
    ('    "coinhistory": js_coinhistory,\n',
     '    "coinhistory": js_coinhistory,\n    "bcnmarkets": js_bcnmarkets,\n'),
])

patch("basicswap/templates/wallet.html", [
    ('<section class="p-6">\n   <div class="lg:container mx-auto">\n    <div class="flex items-center">\n'
     '      <h4 class="font-semibold text-2xl text-black dark:text-white">Withdraw</h4>',
     "{% if w.cid == '19' %}{% include 'bcn_market.html' %}{% endif %}\n"
     '<section class="p-6">\n   <div class="lg:container mx-auto">\n    <div class="flex items-center">\n'
     '      <h4 class="font-semibold text-2xl text-black dark:text-white">Withdraw</h4>'),
])

# Rate source "bcn-markets": last in the list, so it only fills in for coins the
# others miss (BCN, when CoinGecko's price is older than BasicSwap accepts)
patch("basicswap/oracles.py", [
    ('    "neroswap.com",\n)\n', '    "neroswap.com",\n    "bcn-markets",\n)\n'),
    ('    "neroswap.com": "neroswap",\n}\n',
     '    "neroswap.com": "neroswap",\n    "bcn-markets": "BCN markets (HitBTC)",\n}\n'),
    ("\noracle_fetchers = {\n",
     "\nfrom basicswap.interface.bcn.markets import fetchBCNMarketsRates  # noqa: E402  bcn-p2p\n\noracle_fetchers = {\n"),
    ('    "neroswap.com": fetchNeroswapRates,\n}\n',
     '    "neroswap.com": fetchNeroswapRates,\n    "bcn-markets": fetchBCNMarketsRates,\n}\n'),
])

# Price card on the offers page (CoinGecko price and chart through BasicSwap's own rate system)
patch("basicswap/templates/offers.html", [
    ("    'WOW': {'name': 'Wownero', 'symbol': 'WOW', 'image': 'Wownero.png', 'show': true}\n",
     "    'WOW': {'name': 'Wownero', 'symbol': 'WOW', 'image': 'Wownero.png', 'show': true},\n"
     "    'BCN': {'name': 'Bytecoin', 'symbol': 'BCN', 'image': 'Bytecoin.png', 'show': true}\n"),
    ("'DCR', 'NMC', 'ZANO', 'WOW'] %}", "'DCR', 'NMC', 'ZANO', 'WOW', 'BCN'] %}"),
    # BCN in BTC is ~1e-9: 8 decimals show 0.00000000, so hide that line as for WOW
    ("{% if coin_symbol == 'WOW' %}hidden{% endif %}", "{% if coin_symbol in ('WOW', 'BCN') %}hidden{% endif %}"),
])

# Chart axis: toLocaleString() rounds prices below 0.0005 to "$0" (BCN is ~$0.00004)
patch("basicswap/static/js/pages/offers-pricechart.js", [
    ("              callback: (value) => '$' + value.toLocaleString()\n",
     "              callback: (value) => '$' + (value !== 0 && Math.abs(value) < 0.01\n"
     "                ? Number(value.toPrecision(3)).toString() : value.toLocaleString())\n"),
    # the card script shows the BTC line for every coin but BTC; BCN in BTC rounds to 0.00000000
    ("      if (coin === 'BTC') {\n        btcPriceDiv.style.display = 'none';",
     "      if (coin === 'BTC' || coin === 'BCN') {\n        btcPriceDiv.style.display = 'none';"),
])

patch("basicswap/static/js/modules/config-manager.js", [
    ("                'wownero': { usd: null, btc: null },\n",
     "                'wownero': { usd: null, btc: null },\n                'bytecoin': { usd: null, btc: null },\n"),
])

patch("basicswap/static/js/pages/bid-page.js", [
    ("    const scriptlessCoins = ['XMR', 'WOW'];", "    const scriptlessCoins = ['XMR', 'WOW', 'BCN'];"),
])
