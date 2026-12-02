BCN P2P 0.1.1 - peer-to-peer BCN exchange, EXPERIMENTAL (small sums only)
Other languages: README.es.txt, README.id.txt, README.pt.txt, README.tr.txt, README.uk.txt, README.vi.txt, README.zh.txt

REAL COINS. The escrow scheme has not yet been reviewed by an independent cryptographer. Use only sums you can lose.
Limits for now: at most 50 000 BCN per trade and 50 trades in 24 hours (the app and the arbitrator both check them).
The smallest sum depends on the other coin (the least its network can send); the app tells you when it is too small.

1. Unpack the folder anywhere you can write to and run BCNP2P.exe (Windows 10/11 x64).
   The file is not signed, so Windows warns about an unknown publisher. Check the archive against SHA256SUMS first.
2. Install BCN Wallet 1.1.2 or newer (https://github.com/bytecoinBCN-community/bcn-wallet), open a wallet and turn on
   Settings -> Allow BCN P2P (it asks for the wallet password). BCN P2P then sends deposits from that wallet while it
   is open, from its FIRST address. Turning it off or closing the wallet takes the access back.
   Use a NEW, separate wallet holding only what you plan to trade.
   (Or run your own walletd and enter its address in BCN P2P -> Settings -> Your walletd (RPC).)
3. BCN P2P -> Settings -> Check: the node, the wallet and the arbitrator must have a tick.
4. Create an offer or take one. The seller's BCN go to a 2-of-3 escrow; the buyer pays in the other coin to the
   seller's address shown in the trade; the seller releases the BCN. Press "I have paid" only after the payment is really sent.

- Coins: BTC, XMR, LTC, ETH, USDT-TRC20, USDT-TON, GRAM. Check the other coin's address and network carefully.
- No fee. Both sides must keep the app open. A BCN block takes about 2 minutes; a deposit is confirmed in about 20-30 minutes.
- An offer stays open 24 hours. Disputes are decided by a person (the community arbitrator), so an answer can take time.
- Keys and trades are in the "data" folder; its secrets are not encrypted. Back it up; never share it.
- The app connects to node.bytecoin.community, p2p.bytecoin.community (the message relay), and to HitBTC and
  CoinGecko for the BCN rate (Settings -> BCN rate turns this off).
- Atomic swaps BCN <-> BTC/LTC (experimental, community test): no arbitrator. BasicSwap is inside this archive
  (basicswap folder): Create offer -> Enable atomic swaps. The first time a window sets it up (downloads Particl,
  Litecoin and Bitcoin Core, about 150 MB) and shows a RECOVERY PHRASE: write it down. Then it runs in its own
  minimized window; keep it open while swaps run. Limits: 20 000 BCN per swap, 20 swaps in 24 hours.
  A swap takes about an hour (20 BCN confirmations).

walletd.exe and bcn-escrow.exe: Bytecoin 3.5.1 (https://github.com/bcndev/bytecoin, LGPL-3.0) with the patches in
source-patches. Licence texts are in licenses. Source: https://github.com/bytecoinBCN-community/bcn-p2p
