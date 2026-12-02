# Changelog

## Unreleased (next build)

- Offers load on their own thread right after the start, no longer after the whole trade sync: on some computers the
  list stayed empty for about two minutes.
- While the first offers load, the table says so in the middle, with a moving bar and a hint about slow relays
  (8 languages).
- `data\startup.log`: how long the first trade sync and offer loads took, for the first 10 minutes of a run (no secrets).
- Main network: atomic swaps (BCN ↔ BTC/LTC through the user's own BasicSwap) show only when a BasicSwap address is set
  in Settings, with a warning that they are experimental; the 50 000 BCN / 50 trades limits apply to them too.
- basicswap-bcn (BCN module for BasicSwap): on mainnet at least 20 BCN confirmations before a lock counts; withdrawals
  to Amethyst addresses ("bcnZ…", BCN Wallet) accepted; offers capped at 50 000 BCN (`BCN_MAINNET_MAX_BCN`);
  `BCN_REMOTE_NODE=https://node.bytecoin.community:443` to use a remote node instead of an own 40 GB bytecoind.
- Atomic swaps on the main network, community test: at most 20 000 BCN per swap and 20 swaps in 24 hours (escrow trades
  keep 50 000 / 50; swaps count there too), shown under the swap warning when creating an offer (8 languages).
  basicswap-bcn caps mainnet offers at 20 000 BCN by default and knows the bytecoin 3.5.1-p3 archives.
- First mainnet BCN ↔ LTC swap completed 02.12.2026 (0.01 LTC ↔ 500 BCN, over Nostr, Particl unsynced).
- One archive: BasicSwap with the BCN module is inside (`basicswap\`, built by basicswap-bcn/winpkg, Bytecoin 3.5.1-p2).
  *Create offer → Enable atomic swaps* sets it up in its own window (Particl/Litecoin/Bitcoin Core downloads, recovery
  phrase) and starts it minimized; it starts with the app afterwards. Swaps are visible on the main network even before
  that (greyed, with the enable link); the banner shows the swap limits. Engine commands `bsx-status`, `bsx-start`.
- Offers priced more than 10 times above or below the market are hidden until "Show them" (own offers always shown;
  nothing is hidden without a market price); the deviation past ×10 reads "×40 000" instead of ">+999%"; creating such
  an offer warns (an extra zero?); prices per BCN with 6 significant digits.
- Relay `wss://p2p.bytecoin.community/relay` (`stand/relay_public.py`) also keeps BasicSwap messages (Nostr kind 4859),
  so BasicSwap nodes can use it as their Nostr network; deployed 02.12.2026. Checked: an LTC → BCN offer and its
  revoke passed between two BasicSwap nodes over it while their Particl nodes were not synced.

## 0.1.0 — 29.11.2026 (pre-release)

First public version: 2-of-3 escrow BCN ↔ BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM on the main network;
at most 50 000 BCN per trade and 50 trades in 24 hours; wallet through BCN Wallet 1.1.2+ (Allow BCN P2P);
relay p2p.bytecoin.community; 8 languages.
