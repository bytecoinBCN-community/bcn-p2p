@echo off
rem Started by BCN P2P (Settings - atomic swaps): BasicSwap in its own minimized window, no browser.
rem Closing this window stops BasicSwap; keep it open while swaps run.
setlocal
call "%~dp0env.cmd"
if not exist "%BSX_HOME%\data\basicswap.json" exit /b 1
title BasicSwap BCN - keep open while swaps run
echo BasicSwap for BCN P2P: http://127.0.0.1:%BSX_UI_PORT%/   Keep this window open while swaps run.
"%BSX_PY%" -m basicswap.bin.run --datadir="%BSX_HOME%\data"
