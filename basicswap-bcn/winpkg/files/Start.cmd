@echo off
rem Starts BasicSwap with Bytecoin (BCN). Keep this window open while you trade: closing it stops your swaps.
setlocal
call "%~dp0env.cmd"
if not exist "%BSX_HOME%\data\basicswap.json" (
  echo Not set up yet: run Prepare.cmd first.
  pause
  exit /b 1
)
title BasicSwap BCN - keep open while swaps run
echo BasicSwap opens in your browser at http://127.0.0.1:%BSX_UI_PORT%/ in a minute.
echo In BCN P2P: Settings - BasicSwap address: http://127.0.0.1:%BSX_UI_PORT%
echo To stop: press Ctrl+C in this window and wait until it closes.
start "" /b cmd /c "timeout /t 40 >nul & start http://127.0.0.1:%BSX_UI_PORT%/"
"%BSX_PY%" -m basicswap.bin.run --datadir="%BSX_HOME%\data"
pause
