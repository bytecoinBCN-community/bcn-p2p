# GUI engine (C#, Windows) <-> console tool (Python, 166) on the isolated testnet. TEST ONLY.
# Needs: dist\BCNP2P.exe, node\walletd.exe + node\bcn-escrow.exe (Windows escrow build), and a tunnel
#   ssh -N -L 7447:127.0.0.1:7447 -L 9081:127.0.0.1:9081 user@test-server   (relay + testnet node on 166)
param([string]$Data = "$env:TEMP\bcnp2p-guitest", [string]$Srv = $env:BCNP2P_TEST_SRV)
$ErrorActionPreference = "Continue"
$R = "/srv/hdd/tests/p2p-escrow"; $W = "$R/guitest"
$Exe = "$PSScriptRoot\dist\BCNP2P.exe"; $Bin = "$PSScriptRoot\node"
$script:ok = $true

function Remote([string]$cmd) { ((& ssh -n -T $Srv "$cmd 2>&1" 2>$null) -join "`n") }
function Mh([string]$a) { Remote "python3 -I $R/cli/mh.py $R/bin2 $W $a" }
function P2p($who, [string]$a) {
    $o = Remote "python3 -I $R/cli/bcnp2p.py -d $W/$who $a"
    foreach ($l in ($o -split "`n")) { if ($l) { Write-Host "     $who@166> $l" } }
    $o
}
function Gui([string[]]$a) {
    $out = "$Data\out.txt"
    $p = Start-Process -FilePath $Exe -ArgumentList (@("--data", "`"$Data\gui`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $out
    $o = (Get-Content $out -Raw -Encoding UTF8); if ($o -eq $null) { $o = "" }
    foreach ($l in ($o -split "`r?`n")) { if ($l) { Write-Host "     GUI@PC> $l" } }
    $o
}
function Check($cond, $what) { Write-Host ("   [{0}] {1}" -f $(if ($cond) { "ok" } else { "FAIL" }), $what); if (-not $cond) { $script:ok = $false } }
function CliState($who, $key) { foreach ($l in ((P2p $who "status") -split "`n")) { if ($l -match "^\s*$($key.Substring(0,12))") { $f = ($l.Trim() -split "\s+"); return $(if ($f[1] -eq "arbiter") { $f[2] } else { $f[3] }) } }; "" }
function GuiState($key) { foreach ($l in ((Gui @("status")) -split "`r?`n")) { if ($l.StartsWith($key.Substring(0, 12))) { return ($l -split "\s+")[3] } }; "" }
function SyncAll { P2p seller "sync" | Out-Null; Gui @("sync") | Out-Null; P2p arb1 "sync" | Out-Null; P2p arb2 "sync" | Out-Null }
function SyncUntil([scriptblock]$cond, $what) { for ($i = 0; $i -lt 12; $i++) { SyncAll; if (& $cond) { Check $true $what; return } }; Check $false $what }
function Mine($n) { Mh "mine $n $script:maddr 127.0.0.1:9081" | Out-Null; Start-Sleep 3 }
function BuyerRpc($method) {
    $b = '{"jsonrpc":"2.0","id":1,"method":"' + $method + '","params":{}}'
    (Invoke-RestMethod -Uri "http://127.0.0.1:9573/json_rpc" -Method Post -Body $b -ContentType "application/json").result
}
function BuyerBal { $r = BuyerRpc "get_balance"; ($r.spendable + $r.locked_or_unconfirmed) / 1e8 }

Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force "$Data\wd-buyer" | Out-Null
Write-Host "=== 0. infrastructure (166: relay, node, miner, seller; PC: buyer walletd.exe)"
Remote "python3 -I $R/cli/mh.py $R/bin2 $W stopall; rm -rf $W" | Out-Null
Write-Host "   " (Mh "relay-start 7447") (Mh "node-start")
$script:maddr = Mh "wallet-start miner 9371 127.0.0.1:9081"
Mine 40
$saddr = Mh "wallet-start seller 9372 127.0.0.1:9081"
for ($i = 0; $i -lt 60 -and [double](Mh "bal 9371") -lt 3100; $i++) { Start-Sleep 2 }
Mh "send 9371 $saddr 3000" | Out-Null; Mine 12
$mn = (& "$Bin\walletd.exe" --create-mnemonic | Select-Object -Last 1).Trim()
"$mn`n`nx`nx`n" | & "$Bin\walletd.exe" --net=test --wallet-file="$Data\buyer.wallet" --create-wallet --data-folder="$Data\wd-buyer" | Out-Null
Set-Content "$Data\pw.txt" "x`n`n" -NoNewline -Encoding Ascii
$wd = Start-Process -FilePath "$Bin\walletd.exe" -ArgumentList "--net=test", "--wallet-file=`"$Data\buyer.wallet`"", "--data-folder=`"$Data\wd-buyer`"", "--bytecoind-remote-address=127.0.0.1:9081", "--walletd-bind-address=127.0.0.1:9573" -RedirectStandardInput "$Data\pw.txt" -RedirectStandardOutput "$Data\walletd.log" -RedirectStandardError "$Data\walletd.err" -PassThru -WindowStyle Hidden
for ($i = 0; $i -lt 60; $i++) { try { $baddr = (BuyerRpc "get_addresses").addresses[0]; if ($baddr) { break } } catch { Start-Sleep 2 } }
Check ($baddr -like "bcn*") "Windows walletd.exe (escrow build) runs the buyer wallet: $baddr"

Write-Host "=== 1. users: seller + 2 arbitrators on 166 (console), buyer on PC (GUI engine)"
P2p seller "init --name seller --relay ws://127.0.0.1:7447 --walletd http://127.0.0.1:9372 --node 127.0.0.1:9081 --bin $R/bin2 --arbiters $W/arbiters.json" | Out-Null
$arbs = @(); foreach ($a in "arb1", "arb2") { $j = ((P2p $a "init --name $a --relay ws://127.0.0.1:7447 --bin $R/bin2 --arbiters $W/arbiters.json") -split "`n" | Select-Object -Last 1) | ConvertFrom-Json; $arbs += $j }
$list = "[" + (($arbs | ForEach-Object { '{"name":"' + $_.name + '","nostr":"' + $_.nostr + '","escrow":"' + $_.escrow + '"}' }) -join ",") + "]"
Remote ("echo " + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($list)) + " | base64 -d > $W/arbiters.json") | Out-Null
[IO.File]::WriteAllText("$Data\arbiters.json", $list)
Gui @("setup", "ws://127.0.0.1:7447", "127.0.0.1:9081", "http://127.0.0.1:9573", $Bin, "$Data\arbiters.json") | Out-Null
Gui @("whoami") | Out-Null

Write-Host "=== 2. scenario 1: console seller sells 1000 BCN for BTC, GUI buyer takes, release"
$o = P2p seller "offer --side sell --amount 1000 --coin BTC --total 0.0125 --xaddr tb1qconsoleseller"
$k1 = ($o -split "\s+")[1].TrimEnd(":")
$o = Gui @("offers"); Check ($o -match $k1) "GUI engine sees the console offer"
Check ($o -match "$k1.*\[escrow v2\]") "GUI engine reads the offer's trade protocol: escrow v2"
Gui @("take", $k1.Substring(0, 10)) | Out-Null
SyncUntil { (CliState seller $k1) -eq "READY" -and (GuiState $k1) -eq "READY" } "escrow key ready on both (C# and Python agree)"
$st1 = Remote "cat $W/seller/trades/$k1.json" | ConvertFrom-Json
$gt1 = Get-Content "$Data\gui\trades\$k1.json" -Raw | ConvertFrom-Json
$sha = [Security.Cryptography.SHA256]::Create()
$v2 = -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes("bcn-p2p-trade-v2|escrow|2|$k1|$($st1.nonce_m)|$($st1.nonce_t)")) | ForEach-Object { $_.ToString("x2") })
Check ($gt1.trade_id -eq $st1.trade_id -and $st1.trade_id -eq $v2) "C# and Python derive the same v2 trade id"

Write-Host "=== 2b. trade protocols in the GUI engine"
$swapId = (Remote "python3 -I $R/cli/pub_offer.py ws://127.0.0.1:7447 test swap 1").Trim()
$legacyId = (Remote "python3 -I $R/cli/pub_offer.py ws://127.0.0.1:7447 test - -").Trim()
$o = Gui @("offers")
Check ($o -match "$swapId.*\[swap v1 \(not supported yet\)\]") "GUI engine lists a swap offer as not supported yet"
Check ($o -match "$legacyId.*\[escrow v1\]") "GUI engine lists an offer without proto tags as escrow v1"
$o = Gui @("take", $swapId.Substring(0, 10)); Check ($o -match "error: .*not supported") "GUI engine refuses to take a swap offer"
$o = Gui @("offer", "sell", "10", "BTC", "0.001", "tb1qx", "swap"); Check ($o -match "error: .*not available") "GUI engine cannot create a swap offer yet"
P2p seller "chat $($k1.Substring(0,10)) hello-gui" | Out-Null
$o = Gui @("sync"); Check ($o -match "hello-gui") "chat console -> GUI"
$b0 = BuyerBal
P2p seller "deposit $($k1.Substring(0,10))" | Out-Null; Mine 10
SyncUntil { (GuiState $k1) -eq "FUNDED" } "GUI buyer sees deposit through walletd.exe view-only escrow wallet"
Gui @("paid", $k1.Substring(0, 10), "btc-gui-1") | Out-Null
SyncUntil { (CliState seller $k1) -eq "PAID" } "console seller sees paid"
P2p seller "release $($k1.Substring(0,10))" | Out-Null
SyncUntil { (GuiState $k1) -eq "CLAIMABLE" } "GUI buyer can claim"
Gui @("claim", $k1.Substring(0, 10)) | Out-Null
Mine 10; Start-Sleep 10
$got = (BuyerBal) - $b0; Check ($got -gt 999.99) "GUI buyer received $got BCN (walletd.exe full escrow wallet sweep)"

Write-Host "=== 3. scenario 2: GUI buyer is maker (GRAM), console seller takes, dispute -> buyer"
$o = Gui @("offer", "buy", "500", "GRAM", "220")
$k2 = (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
P2p seller "take $($k2.Substring(0,10)) --xaddr UQconsoleseller" | Out-Null
SyncUntil { (CliState seller $k2) -eq "READY" -and (GuiState $k2) -eq "READY" } "escrow key ready"
$st = Remote "cat $W/seller/trades/$k2.json" | ConvertFrom-Json; $arb = $st.arb.name; $tid = $st.trade_id
$gt2 = Get-Content "$Data\gui\trades\$k2.json" -Raw | ConvertFrom-Json
Check ($gt2.trade_id -eq $tid -and [int]$st.pv -eq 2 -and $gt2.proto -eq "escrow") "GUI maker offer is escrow v2; the console taker agrees on the trade id"
$b0 = BuyerBal
P2p seller "deposit $($k2.Substring(0,10))" | Out-Null; Mine 10
SyncUntil { (GuiState $k2) -eq "FUNDED" } "GUI buyer sees deposit"
Gui @("paid", $k2.Substring(0, 10), "gram-gui-2") | Out-Null
Gui @("dispute", $k2.Substring(0, 10), "seller-silent") | Out-Null
SyncUntil { (CliState $arb $tid) -eq "DISPUTE" } "arbitrator $arb sees the GUI dispute"
P2p $arb "resolve $($tid.Substring(0,12)) buyer --note checked" | Out-Null
SyncUntil { (GuiState $k2) -eq "CLAIMABLE" } "GUI buyer wins"
Gui @("claim", $k2.Substring(0, 10)) | Out-Null
Mine 10; Start-Sleep 10
$got = (BuyerBal) - $b0; Check ($got -gt 499.99) "GUI buyer received $got BCN after dispute"
SyncAll | Out-Null
Write-Host "=== status"; Gui @("status") | Out-Null; P2p seller "status" | Out-Null
Stop-Process -Id $wd.Id -ErrorAction SilentlyContinue
# the node, relay and walletd on 166 are stopped: left running they held ports 9080/9081/7447 for the next test
Remote "python3 -I $R/cli/mh.py $R/bin2 $W stopall" | Out-Null
Write-Host ("=== RESULT: " + $(if ($script:ok) { "ALL OK" } else { "SOME CHECKS FAILED" }))
