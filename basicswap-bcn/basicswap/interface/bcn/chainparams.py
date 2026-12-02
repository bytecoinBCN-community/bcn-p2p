# -*- coding: utf-8 -*-

# Bytecoin (BCN) for BasicSwap. bcn-p2p, TEST VERSION.
# Distributed under the MIT software license.

import os

BCN_COIN = 10**8
# Amethyst addresses ("bcnZ...", what BCN Wallet creates): prefix 572238, payload spend point S + Sv.
# Swap wallets stay legacy; Amethyst is accepted only where a user's own address is typed (withdrawals).
AMETHYST_PREFIX = 572238
# Main network, first trial: at most this much BCN per offer (env BCN_MAINNET_MAX_BCN, 0 = no limit).
MAINNET_MAX_BCN = int(os.getenv("BCN_MAINNET_MAX_BCN", 20000))
# Main network: at least this many BCN confirmations before a coin B lock counts (low hashrate, see README).
MAINNET_MIN_CONFIRMATIONS = 20


params = {
    "name": "bytecoin",
    "ticker": "BCN",
    "rate_ids": {
        # Aggregate only (no exchange tickers listed there in Nov 2026); per-exchange
        # prices are in the BCN market panel (interface/bcn/markets.py).
        "coingecko.com": "bytecoin",
        # Exchange reference price (interface/bcn/markets.py), used when CoinGecko is stale
        "bcn-markets": "BCN",
    },
    "client": "bcn",
    "blocks_target": 120,
    "decimal_places": 8,
    # BCN legacy addresses (prefix 6, start with "2") are used for swap wallets:
    # they are plain CryptoNote (spend key + view key), like Monero main addresses.
    "mainnet": {
        "rpcport": 8081,  # bytecoind
        "walletrpcport": 8070,  # walletd of the main swap wallet
        "min_amount": 1 * BCN_COIN,
        # BasicSwap checks amount < max_amount: +1 atomic unit so exactly the cap (20 000 BCN) passes, as in BCN P2P
        "max_amount": (MAINNET_MAX_BCN or 10**9) * BCN_COIN + 1,
        "address_prefix": 6,
        "subaddress_prefix": 6,  # BCN has no subaddresses
    },
    "testnet": {
        "rpcport": 9081,
        "walletrpcport": 9070,
        "min_amount": 1 * BCN_COIN,
        "max_amount": 10**9 * BCN_COIN,
        "address_prefix": 6,
        "subaddress_prefix": 6,
    },
    "regtest": {  # BCN has no regtest; BasicSwap regtest runs on BCN --net=test
        "rpcport": 9081,
        "walletrpcport": 9070,
        "min_amount": BCN_COIN // 100,  # tests use small random amounts
        "max_amount": 10**9 * BCN_COIN,
        "address_prefix": 6,
        "subaddress_prefix": 6,
    },
}
