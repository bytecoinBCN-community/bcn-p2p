@echo off
rem BasicSwap with Bytecoin (BCN) for Windows, first-time setup. bcn-p2p, TEST VERSION.
rem Creates the data folder, downloads Particl, Litecoin and Bitcoin Core (checked by GnuPG signatures),
rem unpacks bytecoin 3.5.1-p2 from this package and creates the wallets. Run it once.
setlocal
call "%~dp0env.cmd"
if exist "%BSX_HOME%\data\basicswap.json" (
  echo Already set up: %BSX_HOME%
  echo Run Start.cmd. To start again from scratch, move that folder away first.
  pause
  exit /b 0
)
mkdir "%BSX_HOME%\bin\bytecoin" 2>nul
copy /y "%~dp0bcn\bytecoin-3.5.1-p2-win64.zip" "%BSX_HOME%\bin\bytecoin\" >nul || goto :fail
echo.
echo Setting up BasicSwap in %BSX_HOME%
echo BCN through the community node %BCN_REMOTE_NODE%, Bitcoin and Litecoin in light mode (Electrum servers),
echo Particl only as BasicSwap's key store (offline, no chain download); offers go over Nostr.
echo.
echo IMPORTANT: the setup prints your recovery phrase (mnemonic). Write it down on paper and keep it safe:
echo it is the only way to get your coins back. Never share it.
echo.
pause
"%BSX_PY%" -m basicswap.bin.prepare --datadir="%BSX_HOME%\data" --bindir="%BSX_HOME%\bin" --withcoins=bytecoin,litecoin,bitcoin --light %BSX_PREPARE_ARGS% || goto :fail
"%BSX_PY%" -m basicswap.bin.prepare --datadir="%BSX_HOME%\data" --addnetwork=nostr || goto :fail
rem Particl only holds BasicSwap's keys here: no network, no 10 GB chain sync. A syncing particld answers RPC too
rem slowly and offers failed (02.12.2026). BCN offers and swap messages go over Nostr, so SMSG is off too.
>>"%BSX_HOME%\data\particl\particl.conf" echo connect=0
>>"%BSX_HOME%\data\particl\particl.conf" echo listen=0
>>"%BSX_HOME%\data\particl\particl.conf" echo dnsseed=0
"%BSX_PY%" -m basicswap.bin.prepare --datadir="%BSX_HOME%\data" --disablenetwork=smsg || goto :fail
rem the signature checks leave gpg-agent running; stop it so the folder can be moved
"%~dp0gnupg\bin\gpgconf.exe" --homedir "%BSX_HOME%\data\gnupg" --kill all >nul 2>&1
echo.
echo Done. Write down the recovery phrase above if you have not yet.
echo BCN P2P starts BasicSwap by itself when you close this window; without the app, run Start.cmd.
echo Set a wallet password in BasicSwap (Wallets) before you send coins to it.
pause
exit /b 0
:fail
echo.
echo Setup failed (see above). Nothing was sent anywhere; you can fix the cause and run Prepare.cmd again
echo after moving %BSX_HOME% away.
pause
exit /b 1
