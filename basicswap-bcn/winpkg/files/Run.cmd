@echo off
rem Started by BCN P2P (Settings - atomic swaps): BasicSwap in its own minimized window, no browser.
rem Closing this window stops BasicSwap; keep it open while swaps run. Its output goes to run.log, not to this
rem window: a click into a console window (QuickEdit) would otherwise freeze BasicSwap until Esc.
setlocal
call "%~dp0env.cmd"
if not exist "%BSX_HOME%\data\basicswap.json" exit /b 1
title BasicSwap BCN - keep open while swaps run
echo BasicSwap for BCN P2P: http://127.0.0.1:%BSX_UI_PORT%/
echo Keep this window open while swaps run; closing it stops BasicSwap. Log: %BSX_HOME%\run.log
"%BSX_PY%" -m basicswap.bin.run --datadir="%BSX_HOME%\data" > "%BSX_HOME%\run.log" 2>&1
