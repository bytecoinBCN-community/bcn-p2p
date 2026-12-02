BasicSwap with Bytecoin (BCN) for Windows - TEST VERSION for the community test
================================================================================

Atomic swaps BCN <-> LTC and BCN <-> BTC without an exchange and without an arbitrator:
BasicSwap (by the Particl team, basicswap.org) with the Bytecoin module of bcn-p2p.
Works with the BCN P2P app (Settings - BasicSwap address) or on its own in the browser.

EXPERIMENTAL. The BCN part has not been independently reviewed. Small sums only:
the community test allows at most 20 000 BCN per swap and 20 swaps in 24 hours.

What you need
- Windows 10/11, 64-bit; about 10 GB free disk (most of it is the Particl chain), internet.
- Nothing else: Python, GnuPG and the Bytecoin programs are inside this folder.

First time
1. Unpack this zip into a folder whose path has no special characters, e.g. C:\BasicSwap-BCN.
2. Run Prepare.cmd. It downloads Particl, Litecoin and Bitcoin Core from their official releases
   (checked with GnuPG), sets up the wallets in %LOCALAPPDATA%\BasicSwap-BCN and prints your
   RECOVERY PHRASE. Write it down on paper. Anyone who has it can take your coins; without it
   you cannot restore them.
3. Run Start.cmd. BasicSwap opens at http://127.0.0.1:12700/ . Set a wallet password there
   (Wallets) before you send coins to it.

Every time
- Start.cmd, and keep its window open until your swaps have finished: a swap needs both sides
  online, and BasicSwap refunds a failed swap only while it runs. To stop: Ctrl+C in the window.

How it connects
- BCN: through the community node https://node.bytecoin.community (no 40 GB chain on your disk).
  Your keys stay on your computer; the node only sees the chain.
- Bitcoin, Litecoin: light mode through public Electrum servers.
- Particl: BasicSwap needs particld running. It may still be syncing: offers and swap messages go
  over the community Nostr relay wss://p2p.bytecoin.community/relay .
- A BCN swap waits for 20 BCN confirmations (about 40 minutes), so a swap takes about an hour.
  Offers made here lock for 24 hours: if the other side disappears, your coins come back after that.

Inside
- python\   Python 3.13 with BasicSwap 0.19.2 + the BCN module + coincurve, certifi, python-gnupg
- gnupg\    GnuPG for Windows (portable)
- bcn\      bytecoin-3.5.1-p3-win64.zip, the community core release (reproducible build;
            sha256 7b3eece6db6daf7b3f9662f2a8d11505c1bbb1e78b785a1b13466e73255d8dd0)
- Prepare.cmd, Start.cmd, env.cmd (settings: data folder, node, relay)

Source and help: https://github.com/bytecoinBCN-community/bcn-p2p (basicswap-bcn).
BasicSwap: MIT licence (LICENSE-BasicSwap.txt). GnuPG: GPL v3. Python: PSF licence.
