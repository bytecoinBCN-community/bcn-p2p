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
- Found in the PC ↔ VM mainnet test of 03.12.2026 and fixed:
  - BCN swap wallets on Windows: walletd's cache under `%LOCALAPPDATA%\BasicSwap-BCN\…\<99-char address>.wd\` went past
    MAX_PATH (260) and walletd exited (code 3), so both swaps stopped after the LTC lock. Data folders get short names
    there (`wallets\wd\<16 hex>`); the two stopped swaps were set back to "Script coin locked" in BasicSwap and went on.
  - Particl syncing its chain answered RPC too slowly and offers failed ("timed out, getwalletinfo"): the package now
    runs particld without network (`connect=0`; BasicSwap only needs its keys) and turns SMSG off (offers go over Nostr).
  - BasicSwap's minimum is more than 0.001 LTC / BTC per swap: the form says so, with the BCN amount at the market price
    (0.001 BTC is millions of BCN, above the 20 000 BCN test limit: BTC swaps at market price are not possible yet).
  - Swap balance in the form and a "Swap wallets (BasicSwap)" card on the Wallet page (balances, deposit addresses);
    the app checks the BasicSwap balance (with the network fee) before asking BasicSwap.
  - Swap confirmations no longer speak of escrow; "Offer published" has one OK button; publishing errors open a dialog
    in the middle (a toast was easy to miss); the form is emptied after publishing.
  - "Withdraw the offer" for offers nobody has taken (escrow and swap; the swap offer is revoked in BasicSwap too).
  - A second start brings the open window to the front instead of a message box; the app waits up to 12 minutes for
    BasicSwap to start (particld checks its database after an unclean stop).
- Relay `wss://p2p.bytecoin.community/relay` (`stand/relay_public.py`) also keeps BasicSwap messages (Nostr kind 4859),
  so BasicSwap nodes can use it as their Nostr network; deployed 02.12.2026. Checked: an LTC → BCN offer and its
  revoke passed between two BasicSwap nodes over it while their Particl nodes were not synced.

## 0.1.0 — 29.11.2026 (pre-release)

First public version: 2-of-3 escrow BCN ↔ BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM on the main network;
at most 50 000 BCN per trade and 50 trades in 24 hours; wallet through BCN Wallet 1.1.2+ (Allow BCN P2P);
relay p2p.bytecoin.community; 8 languages.
