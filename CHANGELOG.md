# Changelog

## Unreleased

- Arabic, Persian, Urdu: the maker id in the offers list ("a4c4b7…") lost half of its first letter; the id is laid out
  left to right as a whole and the avatar + id cell is a DockPanel with trimming (a horizontal StackPanel had no width
  limit, so a narrow column cut it at its start). Reported by the handbook session.
- Arabic, Persian, Urdu: the offer price per BCN, its "≈ … USDT", the market reference price, the price in the new
  offer summary and in the trade details showed the coin before the number ("BTC 0.00001"); they get `L.Ltr()` now.
  Reported by the handbook session.
- My trades: a long role/mode line (German "von Ihnen angenommen · Treuhand…") ran under "your move: …" on the right;
  the left lines and "your move" wrap now. Reported by the handbook session.
- The `BCNP2P_SHOT` screenshot hook mirrored Arabic, Persian and Urdu (the brush draws the content without the
  window's right-to-left mirroring); the picture is flipped back now. Reported by the handbook session.
- Arabic, Persian, Urdu: numbers grouped with spaces fell apart into reversed pieces ("8 401.09203 BCN" as
  "BCN 401.09203 8", block "3 677 779" as "779 677 3"), also addresses in groups of 4 and "+5%". Every grouped number,
  address group and ±5% now gets a left-to-right mark (`L.Ltr()`), and for these languages the window language is
  en-US: with an Arabic window language WPF treats the digits as Arabic numbers and no mark helps (the isolate and
  embedding marks U+2066..2069 / U+202A..202C do nothing in WPF on .NET 4.8). Copy buttons in the trade details drop
  the marks. Also the not-grouped amounts of the swap wallets ("0.04999588 LTC") and "≈ … USDT" on the Wallet page,
  the signed amounts of the operations table ("1 000.00213−" → "−1 000.00213") and every shortened hash, key or
  address ("…cf3dca306ed3" → "cf3dca306ed3…").
- `BCNP2P_SHOT` takes exactly the window's rectangle (some ar/fa/ur shots had the window shrunk and shifted in a bigger
  blank picture; not reproduced here, the cause is a guess: the brush took bounds of content sticking out).

- basicswap-bcn (`windows_compat.py`): BasicSwap did not start after a daemon had stopped uncleanly (window closed,
  PC switched off). The daemon's old RPC `.cookie` stayed behind; BasicSwap read it before the new daemon wrote its
  own, every Particl call failed ("incorrect password"), and after 10 minutes BasicSwap gave up without opening its
  page (08.12.2026). `startDaemon` now removes a `.cookie` in the daemon's datadir before starting it. Checked on a
  copy of the package (stale cookies in the datadir and in testnet/ removed, the patch applies once); applied to
  `gui/basicswap-pkg` and to the installed 0.1.1 portable copy on this PC.

## 0.1.1 — 03.12.2026 (pre-release)

- New letter B in the logo (bar on the left, from `design-handoff/web-wallet/logo/logo-coin.svg`, 08.12.2026), as in
  BCN Miner and BCN Wallet. Only the B changed: colours, ring and the lock badge stay. In the window (title bar, menu:
  `Ui.Logo`) and in the icon (`tools/MakeIcon.cs` → `assets/app.ico`, 16–256 px; exe, taskbar, shortcuts), also
  `docs/img/icon.png`. On 16–24 px the B has a thicker outline so it stays readable.
  The screenshots in the READMEs and guides (`gui/screenshots`, `docs/img/<lang>`, `docs/img2/<lang>`: 167 files,
  334 logos) got the new B in place with `gui/tools/LogoFix.cs` (finds the old coin by colour and shape, draws the new
  B at the same size and colours, also under a dialog's dimming); `lang-fa.png` taken again. Not changed: the BasicSwap
  pages (`bsx-*`, no Bytecoin logo) and two unused leftovers `docs/img2/p2p-swap-form.png`, `docs/img2/p2p-wallet.png`
  (title bar).

- 12 more languages in the Windows app (07.12.2026), 20 in all: German, French, Italian, Bulgarian, Hungarian,
  Japanese, Korean, Thai, Hindi, Arabic, Persian, Urdu. 645 keys each, the same `{n}` and line breaks as English
  (checked). Machine translations, not yet checked by native speakers. Arabic, Persian and Urdu mirror the whole
  window (menu on the right); the coin logo stays as it is.
- The main-network limits are said where an amount is chosen: the Create offer summary (escrow: 50 000 BCN per trade,
  50 trades in 24 hours; swaps: 20 000 BCN, 20 swaps, also counted in the 50) and the confirmation when taking an
  offer; the full text on hover over the title-bar warning (the redesign had hidden the banner that carried them).
- `limits_test.ps1` also checks taking an offer (`--engine take-test`: an offer made up locally, the real Take):
  escrow 50 000 BCN / 50 trades, swaps 20 000 BCN / 20 swaps, in both builds. ALL OK; the arbitrator's check
  (`cli/limits_test.py`) ALL OK.
- basicswap-bcn: a network failure on a node or walletd call (DNS "getaddrinfo failed", a refused or dropped
  connection, HTTP 5xx) is a TemporaryError ("no connection to daemon"). Before, the first failed call put every swap
  in progress into "Error" (03.12.2026: the internet was down for some hours at night; both sides' swaps stopped and
  needed a manual edit). Checked on 166: DNS failure and refused connection both come back as TemporaryError.
- basicswap-bcn: a watchdog for the BCN walletd processes. walletd 3.5.1 on a remote node does not come back after a
  long network outage (stays at the old block with "CONNECTION_FAILED"; wallet calls time out and BasicSwap's page
  hangs on them; 04.12.2026 after 5 hours without internet). Once a minute the top block of every walletd is compared
  with the node's; one that is behind and has not moved for 10 minutes while the node answers is stopped and started
  again by the next call (`BCN_WALLETD_STALL_SECONDS`, 0 turns it off). Nothing is done while the node itself does
  not answer. `tests/test_walletd_watchdog.py` ALL OK on 166 (fake node/walletd, and a real walletd).
- Interface redesign from the design handoff (03.12.2026), 8 languages:
  - Every page: the connected wallet in the menu (state dot, name, short address, sync bar; "Connect" when it does not
    answer; details on click), the experimental-network warning short in the title bar, a counter of active trades on
    *My trades*, network · block on its own line.
  - *Wallet* (variant A): one balance strip (available / confirming / in escrow / sync), a table of accounts (main BCN
    and the swap wallets with their actions in the row), a table of operations with the fee in its own column; the QR
    code behind "Receive".
  - *My trades*: tabs with counters (All · N / Active · N / Finished · N), statuses as coloured pills, grey monospace
    trade hashes with role and mode; the trade panel has "Trade #… / mode · created …" with a status pill ("In progress
    · step N of 4"), a "You give → You get" box (swaps), the 4 steps as one horizontal bar (escrow and swap), a "Now" box
    for swaps, the refund time and a keep-open warning; BasicSwap's raw state moved into the collapsed technical details.
    The trade panel always shows a trade of the visible list (a trade hidden by the tab was shown beside another one).
    A withdrawn offer reads "Offer withdrawn" (was "Withdrawn", read as a cancelled trade).
  - *Create offer*: form on the left, "Summary" card on the right (sell/get, price, mode, arbiter, fee, valid, "Paid
    from: <wallet> · <address>", swap limits, the publish button and its warning); side and mode in one row; the market
    price in the total's label; −5% / Market / +5%; coins in two rows.
  - *Offers*: one row of filters (direction, mode, a coin list) and a "+ Create offer" button (the menu item stays); the
    market card without "Volume $0" and "0%", and names the source that does not answer instead of "source errors";
    the "Your move" card links to the active trades.
  - *Profile*: "how others see you" card with a "new member" badge and "To offers"; stats in one row; "No reviews yet";
    keys shortened, each with copy, and "Copy both for an arbiter".
  - *Settings*: four cards in two columns (Appearance with a language list, Arbiters and Wallet and files with
    "Browse…", Network); a dot and a word beside relays, node and walletd.
  - A drop-down list style in the app's colours (light and dark).
  - Review fixes: a gap between the available sum and "BCN"; no balance on the Wallet menu item (the wallet card shows
    it); addresses in one column in the accounts table; no network badge on *Offers* (said once in the menu); the
    publish button is off with the reason while no wallet answers (escrow); one price warning instead of two when the
    price is more than 10 times off; the keep-open warning small and left-aligned.
- *Wallet → swap wallets*: "Open BasicSwap" and "Stop" as buttons side by side (Stop only for the BasicSwap of this
  archive while it answers). Stop is refused while a swap runs or a swap offer is open (a stopped BasicSwap cannot
  finish a swap; after the refund time the other side could take the coins); otherwise it asks once and stops
  BasicSwap cleanly through its own shutdown link. The coins stay in the swap wallets; "Start BasicSwap" brings it back.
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
