@echo off
rem Settings shared by Prepare.cmd and Start.cmd. Change BSX_HOME here to keep the data elsewhere.
if "%BSX_HOME%"=="" set "BSX_HOME=%LOCALAPPDATA%\BasicSwap-BCN"
set "BSX_PY=%~dp0python\python.exe"
rem GnuPG from this package (portable mode), checks the Particl, Litecoin and Bitcoin downloads
set "PATH=%~dp0gnupg\bin;%PATH%"
rem Python on Windows does not fetch missing root certificates; use the bundled ones (certifi)
set "SSL_CERT_FILE=%~dp0python\Lib\site-packages\certifi\cacert.pem"
rem BCN: community node instead of an own 40 GB bytecoind, release 3.5.1-p2 (sha256 pinned in the code)
set "BCN_REMOTE_NODE=https://node.bytecoin.community:443"
set "BCN_VERSION_TAG=-p2"
rem Offers and swap messages over the community Nostr relay
set "NOSTR_RELAYS=wss://p2p.bytecoin.community/relay"
set "PYTHONNOUSERSITE=1"
rem Web UI port; with BSX_PREPARE_ARGS=--portoffset=N at setup it is 12700+N
if "%BSX_UI_PORT%"=="" set "BSX_UI_PORT=12700"
