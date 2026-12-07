# BCN P2P — Windows GUI (0.1.0-test)

WPF app for the mode-B escrow exchange (SPEC §5): offers, my trades (4 steps + chat), create offer, profile, settings,
arbitrator panel. 20 languages (Arabic, Persian and Urdu right to left); dark + light theme. **Test build: isolated testnet only.**

![dark](screenshots/trade-dark.png)
![light](screenshots/trade-light.png)

*Live testnet trade 21.11.2026: GUI buyer, console seller on 166; BCN is in escrow, buyer is to pay 2.4 XMR.*

## Parts

| File | What |
|---|---|
| `src/Nostr.cs` | secp256k1 / BIP-340, NIP-44 v2, NIP-59 gift wrap, WebSocket relay client; self-test on start |
| `src/Engine.cs` | C# port of `cli/bcnp2p.py` — same messages and states, wire-compatible |
| `src/MainWindow.cs` | UI; background sync every 6 s |
| `src/App.cs` | `--data DIR`, `--selftest`, `--engine <cmd>` (headless, used by tests) |
| `node/` | `walletd.exe` + `bcn-escrow.exe` — bytecoin 3.5.1 + escrow patch, cross-built by `../walletd-escrow/Dockerfile.win` |

Build: `powershell -File build.ps1` → `dist\BCNP2P.exe` (+ `dist\node`). Needs only .NET Framework 4.8 (csc.exe).

Test hooks (env): `BCNP2P_OPEN=<trade key>` opens that trade; `BCNP2P_SHOT=<file.png>` renders the window and exits.

## Forged messages (23.11.2026, SPEC §6.2)

`forged_test.ps1 -Victim py|gui`: an attacker (`../cli/forge.py` on 166) sends each engine forged or out-of-place
protocol messages through the test relay.

**Before the fix** these attacks worked in both engines:
- `paid` or `dispute` sent to a party that could already claim moved its trade back, so the claim button disappeared;
- `claimed` during a dispute closed the trade, so the arbitrator's share was never read;
- the arbitrator could report "paid";
- `paid` for another trade id was accepted;
- the seller could file a dispute as the buyer, so the arbitrator would send the key share to the wrong party.

The GUI engine also showed a stranger's chat message as the counterparty's: a phishing path ("pay to this address instead").

**Now** both engines check each message against one table (`MsgRules` / `MSG_RULES`): sender, trade id, side and state.
- **Early messages:** a message that comes early is kept and tried again after each sync, not dropped.
- **Shares:** a party takes only the key share it lacks.
- **Takes:** a malformed take is ignored before the offer is marked taken.
- **Arbitrator:** it binds each side to a key at `arb_setup`.

A review of the same code (by its author, not independent) found six more problems, all fixed. Among them: early messages
were lost, one broken message stopped the console engine's sync, and a bad share could erase a party's own share.
Not tested: a swap whose first bid failed and a second one went on.

**Result:** 22 checks per engine, **ALL OK** for both. The regular trades still pass: `test_cli.py`, `gui_test.ps1` and
`swap_test.ps1` ALL OK; `stand_test.ps1` (../stand) ALL OK.

## Portable test preview (25.11.2026)

`pack.ps1` -> `release\BCNP2P-0.1.0-test-win-portable.zip` + `SHA256SUMS.txt`. Testnet only, unsigned. Settings, keys, trades and the
test wallet stay in the `data` folder; the archive also has licences and the source patches of `walletd.exe` / `bcn-escrow.exe`.
- A new profile uses the public stand (`../stand`). `TestWallet.cs` runs `walletd.exe` on 127.0.0.1:18070 while the window is open; only for that default address.
- Settings -> **Get test BCN** asks the stand's faucet.
- In test mode the app refuses a walletd or node on the main network.

`portable_test.ps1` (real window, pressed through UI Automation; folder with spaces, then moved): ALL OK.
Not tested: a computer other than the build PC, a trade clicked through by hand, two people on different networks.

## Wallet (25.11.2026)

`src/EngineWallet.cs` (read only, except `SendTest` for the app's own test wallet), `src/WalletPage.cs`: a card in the side panel (spendable, pending with blocks to go, own BCN in escrow, claimable), page 5 *Wallet* (address, QR, operations linked to trades, sending), available BCN in the create form and take dialog, deposit button disabled with the reason. A walletd on another network: no balance, no address. `wallet_test.ps1`, `deposit_msg_test.ps1`. Sending was not tested.

## Trade history, payment addresses, message queue (25.11.2026)

- **Kept with a trade:** `times` (when each state began, this computer's clock), `rate`/`rate_end`, `deposit_fee`, `claim_to`, `claim_amount`, `claim_fee`, `note`. Older trades show *no data*, nothing is invented. Log lines have the date.
- **My trades:** Active / Finished / All, dates, the result in words, details with Copy, a private note.
- **`src/PayAddress.cs`:** pasted text is cleaned; checksums of BTC, LTC, XMR, ETH, TRON, TON. Main network: a wrong address is refused. Testnet: only a warning (testers invent addresses). A counterparty's address must be short printable ASCII, and the buyer is told if it is not valid.
- **Order:** a deposit is saved as locked before the coins go, and a message no relay accepts waits in `outbox`. Before, a dead relay left the trade READY and the coins could be deposited twice. The console engine has the same order since 26.11.2026 (`cli/deposit_test.py`).
- Test: `history_test.ps1`.

## Crashes, offline days, other versions (26.11.2026)

Found and fixed (GUI and console engine):
- **Saving:** a trade file and `settings.json` are written to disk in full and swapped in one step, the old one kept as `.bak`; a cut or missing file is read from `.tmp`/`.bak`; settings nobody can read are kept aside (`.broken-<time>`), never written over. Before, a crash between delete and rename lost the trade from the list, or made new keys.
- **Leftover walletd:** a killed app left the escrow view walletd running, it held the wallet file and every later start failed (`walletd exited`, the trade stuck). Children now live in a Windows job that closes with the app (`src/ChildJob.cs`; Linux: `PR_SET_PDEATHSIG`), and a leftover on the same wallet file is stopped before a start.
- **Offline for days:** gift wraps carry a time up to 2 days before sending, the search went 3 days back, so a computer off for more than a day could miss "paid" or "release". The search now starts 2 days before the oldest open trade began (at most 30 days).
- **A message whose answer found no relay** was marked seen and lost (a take: the offer stayed open for nobody). Now it is taken again at the next sync, with the later messages of the same trade after it. Broken messages are not retried.
- **Clock ahead by more than 15 minutes:** relays refuse the offer; the error now says to check the clock.

Tests: `crash_test.ps1` (engine killed at random moments of a deposit, cut files, walletd that never answers), `offline_test.ps1` (a message dated 3.5 days back; the 0.1.0 archive misses it, this build finds it), `stand_more_test.ps1 -Case R|O|C1|C2` on the public stand: R = 35 syncs killed, the buyer's data folder moved mid-trade, the seller's relay dead on release, the claim killed and repeated; O = started on the 0.1.0 archive, finished on this build in the same folder; C1 = window sells, console on the VPS buys; C2 = console sells with its clock 30 min behind, window buys. All ALL OK, the buyer got 999.99842 BCN once each time. Not tested: a chain reorganisation (needs a second miner; it would disturb the stand for others).

## Time, two programs, a breaking network, load (26.11.2026)

Found and fixed (GUI engine; console: see the end):
- **Clock:** not checked before. Now measured against the network (the node's HTTP `Date`, else the newest block); more than 15 min off stops publishing and taking with the reason and a red banner (relays refuse records "from the future"; an offer of a clock behind by a day looks expired). The escrow wallet scans from that much earlier, so a deposit is not missed. Test hook: `BCNP2P_TIME_SHIFT=+2d` moves only this app's clock.
- **An own offer never ended:** it stayed "active" and took late takes. Now `EXPIRED` 24 h after it was made.
- **Relays keep events for days (the stand: 7):** the last message to each party is published again every 3 days while the trade is open. A repeat is ignored by the receiver (out of place for its state).
- **Two programs on one data folder** (a second window under another spelling of the path, or `--engine` next to the window) could handle the same messages and write the same files: a named mutex per folder now covers every engine operation; the one-window check uses the same normalised key. Two programs starting on a new profile each made their own Nostr and escrow key and one overwrote the other: now made under the lock after a look at the disk. A trade or settings file held by another program (antivirus, backup) is read and written again for a few seconds; a folder that cannot be written gives an error and sends nothing.
- **Network:** a node that accepts and never answers held the escrow wallet start for hours (300 questions x 120 s): now 5 minutes in all, short timeouts, read timeouts on every HTTP call; relay answers are bounded (60 s a query, 20 s a publish).
- **walletd stops syncing for good after a hung connection** (Bytecoin walletd itself; found in `net_test`): after 10 minutes of standing still while the node goes on, the app restarts its own test wallet and tells the user of their own walletd.
- **Load:** relays cut an answer at their limit (many public ones: 500) and the 0.1.0 archive read only the newest 100 of 350 messages on a relay limited to 100: answers are now read page by page. Point multiplication was affine with an inversion per step (190 ms); Jacobian now (8 ms, BIP-340 self-test OK). Event signatures and public keys are remembered; the window redraws only when the trade files changed; *My trades* shows 300 rows at a time; parsed trade files are kept by time and size. A window with 2000 trades: 18% of the machine while idle before, 4% now, no memory or handle growth in 5 minutes.

Results: `par_test.ps1 -N 6` ALL OK in 25 min (VPS load about 0.2). `net_test.ps1` ran 3 times: 2 ALL OK (the last on the final build; walletd stood still after the hang both times, restarting it showed the coins); once both parties did not read the arbitrator's answer for 6 minutes although it was on the relay 20 s after the request, and a manual sync of a copy read it at once, through the same tunnel and proxy: not explained, not seen again.

Tests: `time_test.ps1`, `lock_test.ps1`, `net_test.ps1` (`tools/FaultProxy.cs`: drop / hang / slow / cut), `stall_test.ps1`, `load_test.ps1`, `par_test.ps1` (N trades at once over one tunnel), `stand_more_test.ps1 -Case K` (seller +12 min, buyer -12 min, a repeat in the middle). Not done: a real power cut (needs a virtual machine), a chain reorganisation.

Console engine (`cli/bcnp2p.py`) got the deposit order, the outbox, the retry of net-failed messages, the leftover-walletd fix and the 5-minute escrow wallet limit; it does not have the clock check, `EXPIRED`, the repeat, paging or the read retry yet (on the stand it is used by the arbitrators).

## 166 again (26.11.2026, final build)

Console copy on 166 updated (old one kept in `cli/bak-25.11`). `test_cli.py` (release, buyer wins, seller wins, chat, protocols), `amounts_test`, `forged_test -Victim py` and `-Victim gui`, `gui_test` (GUI engine driven by commands, not by clicks), `swap_test -Scenarios 1,2`: ALL OK. `swap_test -Scenarios 3,4`: all money checks OK (BTC and BCN came back, only fees); the checks "the panel showed the refund in progress" / "the BCN lock" failed: those states lasted less than one sync and were not seen (the trade's `times` confirm the jump, e.g. SWAP_ALOCK > SWAP_REFUNDED). Not a fault of the money path; the panel can skip a short BasicSwap state. Rolling back to the 0.1.0 archive on this build's data: it opens, shows `EXPIRED` raw, sends no queued message.

## Power cuts, arbitrator down, cancel, seller wins, console parity (28.11.2026)

- **Power cuts in virtual machines** (Hyper-V, `Stop-VM -TurnOff` = cable pulled): console engine in Ubuntu (`cli/pcut`): 40/40 rounds, 231 trades, every logged send has its trade LOCKED, no double send, files and keys whole. A file copied into the VM and not synced came back as zeros, so the cut is real. Found there: the console wrote `config.json` (the keys) and `seen.json` in place; now written whole and swapped (`write_json`), an unreadable `seen.json` only costs a re-read. Windows app in a Windows 11 LTSC evaluation VM (`gui/vm`: `make_vm.ps1` unattended install, `PcutWorker.cs`, `pcut_win.ps1`, `vm_shot.ps1`): Windows' own recovery screen stopped the VM after cuts (fixed with `reagentc /disable` + bcdedit), and the worker task did not start on battery power (laptop): later rounds made no trades; the task is recreated, a round without a new trade now fails.
- **Arbitrator that never answers** (`stand_more_test -Case A`): the trade waited for ever, the offer taken. Now any wait before the deposit (maker, arbitrator, key making) ends after 1 hour as ABORTED, "no coins were locked" (GUI and console). ALL OK.
- **Buyer cancels after the deposit** (`-Case X`): the seller took back 999.99842 BCN once. ALL OK.
- **Seller wins a dispute in the window** (`-Case D`): the buyer said "paid", paid nothing; the stand arbitrator decided for the seller; the buyer's trade says LOST; the seller took back 999.99842 BCN once. ALL OK.
- **Console engine caught up with the GUI**: clock check, EXPIRED offers, 3-day repeat, paged relay reads, one-hour setup timeout. `cli/parity_test.py` on the VPS ALL OK; `test_cli` on 166 ALL OK.
- **A hung engine**: once an engine `sync` waited for over an hour with no connection and no child process (escrow-key repeat test, round 18 of 25). Not explained yet. A watchdog (`src/Watchdog.cs`) now writes the stuck thread's stack to crash.log after 15 min; an `--engine` command then ends with an error (proved with the test command `stall`), the window shows a message. The repeat test is running again to catch it.

## Chain reorganisation with a double spend (29.11.2026)

Found: after the deposit got its confirmations (buyer FUNDED) the escrow was never looked at again; a reorganisation that
removes the deposit (e.g. the seller double-spends it on a longer hidden chain, cheap on a small network) left the buyer
being told to pay. Now, while the buyer has not got the BCN, the escrow is looked at again every 10 min
(`BCNP2P_RECHECK_SEC`): a vanished deposit before payment sends the trade back to LOCKED with "do NOT pay" (red in the
window); after "paid" it marks `escrow_lost` and says to open a dispute. GUI and console engine.
Test `cli/reorg_test.py` on 166's isolated testnet: two nodes linked only through cuttable TCP links (restarting a node
can lose a short testnet chain), escrow key, fork, deposit + 8 confirmations on A (buyer FUNDED), the seller's wallet copy
spends the same 3000 BCN on B, B mines a longer chain, links joined, A reorganises (depth 14): buyer back to LOCKED, told
not to pay, "paid" refused. ALL OK. With the re-check switched off (`REORG_RECHECK=99999999999`) the same test must fail.
Also: the buyer's panel shows the seller's pay address in the sum block (no scrolling), a finished trade says
"You bought / Paid" (seller "You sold / Received"); `gui_test` now stops its node and relay on 166.

## Test machines (environment variables)

The test scripts reach their servers through ssh. The addresses are not in the code; set them before a run:
- `BCNP2P_TEST_SRV` — `user@host` of the Linux test server (isolated testnet, relay, BasicSwap test env);
- `BCNP2P_STAND_SSH`, `BCNP2P_STAND_KEY` — `root@host` of the public test stand and the ssh key for it;
- `BCNP2P_VM_USER` — the user in the local Hyper-V Linux VM (`cli/pcut`, `cli/multi.ps1`).

## Main network trial: limits and the main-only build (29.11.2026)

Limits on the main network (none on testnet): at most 50 000 BCN per trade and at most 50 trades in 24 hours (100 000 / 100 until 29.11.2026).
- The app (`Engine.CheckMainLimits`, also for swaps) and the console (`check_main_limits`) refuse a party's own offer
  or take past them; every offer made and every take counts, finished or not.
- The arbitrator (`ArbiterHandle` / `arbiter_handle`) ignores an `arb_setup` above 50 000 BCN or past 50 trades in
  its own 24 hours; the parties then end as ABORTED after the setup timeout, nothing is locked.
- `build.ps1 -Main` → `dist-main\BCNP2P.exe` (`/define:MAINNET`): the network is always main (a profile saved as
  test is read as main), no network switch, test wallet or faucet; own data folder `%APPDATA%\BCN P2P Main`; a new
  profile uses node.bytecoin.community, walletd 127.0.0.1:8070 and the stand's relay; `src\main-arbiters.json` is
  embedded as the arbitrator list. A permanent banner gives the limits. The app also stops when the node or walletd
  is not on the main chain (below block 1 000 000).
- Tests: `cli/limits_test.py` (166) and `limits_test.ps1` (both builds): ALL OK.
- The main arbitrator: `../stand/install-main-arbiter.sh` (service `bcn-p2p-main-arb` on the VPS, keys in
  `/var/lib/bcn-p2p-main`, no wallet; local relay and main node only).

## Offers page and trade panel (29.11.2026, after the first mainnet trades)

- Offers: one list with switches "Buy BCN" / "Sell BCN" and "Escrow" / "Atomic swap" (the last one on in a group stays on)
  plus "Show all"; saved in settings (`offer_filter`). Each row has a "Type" column (blue Buy / orange Sell, shield
  Escrow / ⇄ Swap) and a coloured edge; buying rows first (cheapest first), then selling (dearest first). Swaps only:
  coins other than BTC/LTC are grey; a swap offer without BasicSwap says "Needs BasicSwap" and leads to Settings.
  The main-network build shows no swaps at all (not tested there yet), neither in the list nor in "Create offer".
- Trade panel: wider and resizable, bigger text, a "Now / Your move" box at the top; the seller's pay address is
  explained before the deposit is confirmed; the panel keeps its scroll position; action buttons go grey at once.
- Main build: walletd `bcn-wallet` = the wallet open in BCN Wallet 1.1.2+ with "Allow BCN P2P" on (BcnWalletLink.cs).

## Interface review (26.11.2026)

Trade panel: the actions are fixed under the scrolled part, the sum to pay is large with *Copy the amount*, the seller's address in groups of 4 with a Copy button, the buyer's payment transaction in its own field, chat below the actions with a hint. *My trades*: an orange bar and "Your move: ..." on trades that wait for you; the menu badge counts only those; colours by meaning (green ended well, orange your move, red problem, grey waiting). *Offers*: a "Waiting for you" card instead of a cut trade panel, an empty list says so in the middle with *Create offer*, "no relay answers" instead of "no offers" when nobody answered, the relay dot is green only after a relay really answered. A test-network banner on every page; network badge coloured. Market: an out-of-date rate (CoinGecko days old) is marked, also when "Market price" fills it; 0% is grey. Wallet not answering: red, with what to do and *Open Settings*. Create form: one column, no empty gaps, BCN unit, a confirmation with amounts, price and address before publishing. Settings aligned, nothing clipped. Profile: disputes won / lost / open. Counts without plural forms ("Offers: 3"), 8 languages.

## Amounts (25.11.2026)

`src/Amounts.cs` (same rule in `cli/bcnp2p.py`): a typed comma is a decimal sign, `1,000` is refused as ambiguous, offers must be canonical (SPEC 6.1). Dust (BTC, LTC) is refused; a small sum gets a fee warning (rough limits in `FeeUsd`). Tests: `amounts_test.ps1`, `fill_test.ps1`.

## Languages (23.11.2026)

The same languages and mechanism as BCN Wallet (`../../bcn-wallet-gui`):
- **Languages.** Українська, English, Español, Português, Türkçe, Bahasa Indonesia, Tiếng Việt, 中文.
- **Files.** One `src/lang/<code>.txt` per language: `key = value` lines, `\n` for a line break, `{0}` for a value. 645 keys each.
- **Build.** `build.ps1` embeds every file in the exe.
- **Fallback.** A missing key falls back to English, then to the key itself.
- **Overrides.** A `lang\<code>.txt` next to the exe overrides or adds a translation without a rebuild.
- **Choice.** Settings → Language: *System* (the Windows UI language if it is one of the 8, else English) or one of the 8. It switches at once and is kept in `settings.json` (`"language"`).
- **Chinese.** The font falls back to Microsoft YaHei UI, and the window language is set to `zh-CN`, so Chinese glyphs render correctly.
- **Site link.** The "Bytecoin Community" link opens the site in the UI language: `bytecoin.community/<code>/`.
- **Check.** All 8 files have the same keys and the same `{n}` and `\n` in every line.
- **Not translated.** Texts that come from BasicSwap (its bid states) stay in English.

**12 more (07.12.2026):** Deutsch, Français, Italiano, Български, Magyar, 日本語, 한국어, ไทย, हिन्दी, العربية, فارسی, اردو — 20 in all, 645 keys each, same `{n}` and `\n` as English (checked).
- These are machine translations, not yet checked by native speakers (each file says so in its first line).
- **Right to left.** Arabic, Persian and Urdu mirror the whole window (`FlowDirection`): the menu on the right, the window buttons on the left; the coin logo is kept unmirrored. Checked on a screen capture (PrintWindow returns such a window mirrored, so screenshots of it must be taken from the screen).
- *System* picks one of the 20 when Windows uses it.
- The 30-day price chart and the logo stay left to right; offer-list headers wrap only between words.

![Persian, main build](screenshots/lang-fa.png)
![Japanese, main build](screenshots/lang-ja.png)

## Test 21.11.2026 — `gui_test.ps1`, ALL OK

PC: GUI engine + Windows `walletd.exe` (buyer). 166 (via ssh tunnel on 127.0.0.1): relay, testnet node, miner,
console seller and 2 arbitrators.

1. Console seller sells 1000 BCN for BTC; GUI takes. Escrow key agrees between C# and Python, chat console→GUI,
   deposit seen through the view-only escrow wallet in `walletd.exe`, paid → release → GUI claims **999.998 BCN**.
2. GUI is maker (buy 500 BCN for GRAM); console seller takes; GUI opens a dispute; arbitrator rules for the buyer →
   GUI claims **499.998 BCN**.

## Trade mode (22.11.2026, SPEC §6.1)

The trade protocol is a property of each offer: Nostr tags `proto` (`escrow` | `swap`) and `pv`.

- **Code.** `src/Protocols.cs`:
  - `ITradeProtocol`, with `EscrowProtocol` (versions 1–2, new offers v2) and `SwapProtocol` (known, not available yet);
  - trade id v2 = `sha256("bcn-p2p-trade-v2|proto|pv|offer|nonce_m|nonce_t")`; escrow v1 ids are unchanged.
  - The escrow state machine still lives in `Engine`; it moves into `EscrowProtocol` when `SwapProtocol` gets one.
- **Offers page.** A mode filter (all / escrow / swap), the mode under each maker.
  - Swap offers show a disabled **Coming soon** button, with a tooltip.
  - An unknown protocol version shows **Update the app**.
- **Create offer.** A **Trade mode** field: *Escrow 2-of-3* or *Swap (coming soon)*, disabled.
- **Engine.**
  - `take` and `arb_setup` carry `proto`/`pv`; a maker ignores a take for another protocol or version.
  - Arbitrators serve escrow only.
  - An offer without tags is escrow v1, so offers of older clients can still be taken.
- **Test hook** `BCNP2P_PAGE=<n>` opens page n for screenshots.

![offers](screenshots/offers-modes.png)
![create](screenshots/create-mode.png)

Test 23.11.2026, `gui_test.ps1` against 166 (now over the LAN, `-Srv user@test-server` by default) — **ALL OK**:
- the GUI engine reads a console offer as escrow v2; C# and Python derive the same v2 trade id;
- the GUI engine shows a swap offer as not supported yet and an untagged offer as escrow v1;
- it refuses to take the swap offer and to create one;
- release and dispute scenarios as before (999.998 and 499.998 BCN claimed); the GUI-made offer is escrow v2.

## BCN rate (23.11.2026)

`src/Market.cs` uses the same method as the BasicSwap panel (`../basicswap-bcn`, `markets.py`):
- **Markets.** HitBTC BCN/USDT, BCN/BTC, BCN/ETH, each converted to USDT with HitBTC's BTC/ETH price.
- **Reference price.** Taken only from pairs that traded in the last 7 days, weighted by 7-day volume:
  1–2 pairs: weighted average; 3 or more: weighted median; none: median of last prices, marked *indicative*.
- **Other coins.** CoinGecko gives the USD rates of the app's coins: BTC, XMR, LTC, ETH, USDT, and GRAM (`the-open-network`; the `gram` id is an old, dead coin).
- **Refresh.** Every 5 min on its own thread; the ↻ button forces it.

**Where it shows:**
- **Offers page, "BCN market" card:**
  - reference price and how it was built; volume for 24 h and 7 days;
  - "no trades in 24 hours";
  - every pair with its USDT price, last trade, spread and deviation;
  - CoinGecko with its update time;
  - a 30-day sparkline with the reference dashed.
- **Every offer:** its price in USDT and the deviation from the market. Green below 10%, orange from 10%, red from 25%.
- **Create offer:** the market price in the chosen coin and the deviation of your price, with a hint when you sell cheap or buy dear.
- **Create offer, "Market price" button (25.11.2026):** fills the total from the amount at the reference price (4 significant digits) and follows the amount and the coin until a total is typed. A rate refresh never changes it. Nothing is filled when the rate is off, missing or over 30 min old. `fill_test.ps1` (real window): ALL OK.
- **Take dialog:** a warning when the offer is ≥ 10% off the market.
- Warnings never block a trade: the market is thin, and the reference itself can be off.

**Privacy.** The app calls `api.hitbtc.com` and `api.coingecko.com` from the user's computer. Settings → **BCN rate**
can turn it off (`"market": false` in settings.json).

**Test hooks:** `BCNP2P_FILL=<amount>|<total>` pre-fills the create form; `--engine market` prints the market headless.

![offers with market](screenshots/offers-market.png)
![create with market](screenshots/create-market.png)

Live check 23.11.2026: reference 0.0000406 USDT (average of BCN/BTC and BCN/USDT), BCN/BTC +10.6%, BCN/USDT −26.3%,
BCN/ETH +452% (idle 32 days), CoinGecko +9.6% (updated 20 h earlier).

## Atomic swaps through BasicSwap (23.11.2026, SPEC §3.1 and §6.1)

`src/EngineSwap.cs`: the trade protocol `swap` v1. The app holds no swap keys or coins: each side runs its own
BasicSwap with BCN (`../basicswap-bcn`), and the app drives it over BasicSwap's JSON API (POST only).
Settings → **BasicSwap (API)**, e.g. `http://127.0.0.1:12700`; empty = swaps off, as before.

- **Maker.** Its BasicSwap creates an adaptor-sig offer with the "Accept All" automation. The app publishes the
  Nostr offer with tags `proto=swap`, `pv=1`, `bsx=<BasicSwap offer id>`.
- **Taker.** Once its BasicSwap has received that offer over BasicSwap's network, the app bids for the full amount
  (`bids/new`). Before that it says "your BasicSwap has not received this offer yet".
- **Both apps** poll `bids/<id>` and show four steps:
  1. accepted;
  2. BTC/LTC locked;
  3. BCN locked;
  4. both claimed.

  The panel also shows BasicSwap's state and description, and when a refund becomes possible (`coin_a_lock_refund_tx_est_final`).
  BasicSwap reports "Delaying" between later steps too, so the steps only move forward.
- **UI.**
  - Swap offers have a working Take button; the create form has **Atomic swap**, with BTC/LTC only and no receive address.
  - The take dialog explains who locks what.
  - Settings → Check also checks BasicSwap.
- **Selling BCN for BTC at market price works with basicswap-bcn's rate precision patch.**
  - The problem: BasicSwap's rate in BTC per BCN is below 1 satoshi (~6.6e-10), so stock BasicSwap rounds it to 0
    and refuses the bid.
  - `../basicswap-bcn/rate_precision.py` makes it check bids by amounts; `register_bcn.py` applies it.
  - A BasicSwap without the patch makes the app say so ("install BCN with basicswap-bcn").

Test 23.11.2026 — `swap_test.ps1`: two GUI engines on this PC, each with its own BasicSwap on 166 (test env
`../basicswap-bcn/tests/test_bcn_serve.py`, API 1800/1801 through ssh -L), Nostr relay on 166 — **ALL OK**:
1. A sells 1000 BCN for 0.01 BTC, B takes. Both engines reach SWAP_DONE; BCN moved maker −1000.012, taker +999.998.
   Since the rate precision patch this scenario sells 2 500 000 BCN for 0.0017 BTC, the market price: SWAP_DONE on
   both, BCN maker −2 500 000.018, taker +2 499 999.998 (23.11.2026, ALL OK).
2. B buys 2000 BCN for 0.03 BTC, A takes. Both reach SWAP_DONE; BCN taker −2000.002, maker +1999.998.
3. A live swap at market price (A buys 2 500 000 BCN for 0.0017 BTC, B takes) for the screenshots: completed.

![swap offers](screenshots/swap-offers.png)
![swap in progress](screenshots/swap-trade.png)
![swap create](screenshots/swap-create.png)

### Refunds (23.11.2026)

BasicSwap refunds by itself; the app only reads the bid and says what happens to the user's coins.
- **States.**
  - `SWAP_REFUNDING`: "Script pre-refund tx in chain", "Scriptless tx recovered", "…sending mercy", "…recovering".
  - `SWAP_REFUNDED`: "Failed, refunded".
  - `SWAP_SWIPED`: "Failed, swiped": the BTC buyer did not refund before the second timer, so the BCN seller took the BTC. The app keeps reading the bid after this, because the mercy output may still follow.
  - `SWAP_FAILED`: every other failure.
- **Fix.** Once a trade is on the refund path, a later "Delaying" no longer moves it back to a step. Before, "pre-refund" showed as step 1.
- **Panel.**
  - The steps show how far the swap got: `swap_reached`.
  - A box says what happens to *your* coins. It depends on the side (BTC buyer or BCN seller) and on whether BCN was locked.
  - Red only where coins may be lost; orange for refunds, and for "nothing was locked, nothing lost".
- **Test hooks** (testnet only; BasicSwap honours them only in debug mode):
  - `BCNP2P_SWAP_LOCK_BLOCKS=<n>`: the offer locks by n blocks instead of 24 h.
  - `BCNP2P_SWAP_DEBUGIND=<n>`: the bid carries a BasicSwap `DebugTypes` value.

Test 23.11.2026, `swap_test.ps1 -Scenarios "3,4"` (lock 32 blocks) — **ALL OK**:
3. **B's BasicSwap stops after A's BTC lock**, as if B went away (debug type 1).
   - A: `SWAP_ALOCK` → `SWAP_REFUNDING` → `SWAP_REFUNDED`, BTC back minus 0.0000045 fee.
   - B: "Failed, nothing to recover", BCN untouched.
4. **B locks BCN wrongly, A refuses it** (debug type 5).
   - A: `SWAP_REFUNDING` → `SWAP_REFUNDED`, BTC back minus fee.
   - B: `SWAP_BLOCK` → `SWAP_REFUNDING` → `SWAP_REFUNDED`, BCN back minus 0.02.

The swipe path was not run through the app: it needs a BasicSwap that does not refund in time. `basicswap-bcn` tests 05/06 cover it.

![buyer refunded](screenshots/swap-refunded-buyer.png)
![seller, nothing locked](screenshots/swap-failed-seller.png)
![seller refunded](screenshots/swap-refunded-seller.png)

Not yet:
- Chat for swap trades (no Nostr messages are needed).
- Windows BasicSwap: officially only through WSL/Docker.

Not yet (escrow): offers/create/profile screens driven by hand, arbitrator panel in a live dispute, installer, signing.
