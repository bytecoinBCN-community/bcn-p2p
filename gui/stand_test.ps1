# A trade against the public TEST stand (../stand): two GUI engines on this PC, arbitrators on the stand. TEST ONLY.
# Default addresses go through a tunnel:
#   ssh -N -L 17447:127.0.0.1:7447 -L 19081:127.0.0.1:9081 -L 17448:127.0.0.1:7448 root@VPS
# With the public name: -Relay wss://p2p-test.bytecoin.community/relay -Node https://p2p-test.bytecoin.community:443
#                       -Faucet https://p2p-test.bytecoin.community/faucet
param([string]$Relay = "ws://127.0.0.1:17447", [string]$Node = "127.0.0.1:19081", [string]$Faucet = "http://127.0.0.1:17448/faucet",
      [string]$Arbiters, [string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY, [string]$Data = "$env:TEMP\bcnp2p-stand")
$ErrorActionPreference = "Continue"; $script:good = $true; $procs = @()
$Exe = "$PSScriptRoot\dist\BCNP2P.exe"; $Bin = "$PSScriptRoot\node"
function Check($c, $what) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $what); if (-not $c) { $script:good = $false } }
function Eng($who, [string[]]$a) {
    $out = "$Data\out-$who.txt"
    Start-Process -FilePath $Exe -ArgumentList (@("--data", "`"$Data\$who`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -Wait -NoNewWindow -RedirectStandardOutput $out | Out-Null
    $o = Get-Content $out -Raw -Encoding UTF8; if ($o -eq $null) { $o = "" }
    foreach ($l in ($o -split "`r?`n")) { if ($l) { Write-Host "     $who> $l" } }; $o
}
function State($who, $k) { foreach ($l in ((Eng $who @("status")) -split "`r?`n")) { if ($l.StartsWith($k.Substring(0, 12))) { return ($l -split "\s+")[3] } }; "" }
function Rpc($port, $m) { (Invoke-RestMethod -Uri "http://127.0.0.1:$port/json_rpc" -Method Post -Body "{`"jsonrpc`":`"2.0`",`"id`":1,`"method`":`"$m`",`"params`":{}}" -ContentType "application/json" -TimeoutSec 20).result }
function Bal($port) { $b = Rpc $port "get_balance"; ($b.spendable + $b.locked_or_unconfirmed) / 1e8 }
function Until([scriptblock]$c, $what, $secs = 1500) {
    $t0 = Get-Date
    while (((Get-Date) - $t0).TotalSeconds -lt $secs) { Eng A @("sync") | Out-Null; Eng B @("sync") | Out-Null; if (& $c) { Check $true $what; return }; Start-Sleep 5 }
    Check $false $what
}
function Wallet($name, $port) {
    New-Item -ItemType Directory -Force "$Data\wd-$name" | Out-Null
    $mn = (& "$Bin\walletd.exe" --create-mnemonic | Select-Object -Last 1).Trim()
    $in = "$Data\$name.in"; [IO.File]::WriteAllText($in, "$mn`n`nx`nx`n")
    & cmd /c "`"$Bin\walletd.exe`" --net=test --wallet-file=$Data\$name.wallet --create-wallet --data-folder=$Data\wd-$name < $in" | Out-Null
    [IO.File]::WriteAllText($in, "x`n`n")
    $script:procs += Start-Process "$Bin\walletd.exe" -ArgumentList "--net=test --wallet-file=$Data\$name.wallet --data-folder=$Data\wd-$name --bytecoind-remote-address=$Node --walletd-bind-address=127.0.0.1:$port" -RedirectStandardInput $in -RedirectStandardOutput "$Data\$name.log" -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 60; $i++) { try { $a = (Rpc $port "get_addresses").addresses[0]; if ($a) { return $a } } catch { }; Start-Sleep 1 }
}
function Arb([string]$cmd) { & ssh -n -T -i $Key $Vps "runuser -u bcnp2ptest -- $cmd" }

try {
    Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data | Out-Null
    if (-not $Arbiters) { $Arbiters = "$Data\arbiters.json"; [IO.File]::WriteAllText($Arbiters, ((Arb "cat /var/lib/bcn-p2p-test/arbiters.json") -join "`n")) }
    Write-Host "=== 0. wallets and faucet"
    $sa = Wallet "A" 9471; $ba = Wallet "B" 9472
    Check ($sa -and $ba) "both walletd.exe run on the stand's node"
    $r = Invoke-RestMethod -Uri $Faucet -Method Post -Body "{`"address`":`"$sa`"}" -ContentType "application/json"
    Check ($r.sent -eq 3000) "faucet sent $($r.sent) test BCN"
    foreach ($w in @(@("A", 9471), @("B", 9472))) { Eng $w[0] @("setup", $Relay, $Node, "http://127.0.0.1:$($w[1])", $Bin, $Arbiters) | Out-Null }
    $t0 = Get-Date; while (((Rpc 9471 "get_balance").spendable -lt 3000e8) -and ((Get-Date) - $t0).TotalSeconds -lt 1800) { Start-Sleep 10 }
    Check ((Rpc 9471 "get_balance").spendable -ge 3000e8) "faucet BCN are spendable after $([int]((Get-Date) - $t0).TotalMinutes) min"
    foreach ($n in 1, 2) {
        Write-Host "=== $n. A sells 1000 BCN, B buys: $(if ($n -eq 1) { 'release' } else { 'dispute, the stand arbitrator decides for B' })"
        $o = Eng A @("offer", "sell", "1000", "BTC", "0.01", "tb1qstandtest")
        $k = (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
        Check ((Eng B @("offers")) -match $k) "B sees A's offer on the stand relay"
        Eng B @("take", $k.Substring(0, 10)) | Out-Null
        Until { (State A $k) -eq "READY" -and (State B $k) -eq "READY" } "escrow key ready: the stand arbitrator answered by itself" 300
        # change of the first deposit needs confirmations
        $t0 = Get-Date; while (((Rpc 9471 "get_balance").spendable -lt 1001e8) -and ((Get-Date) - $t0).TotalSeconds -lt 1800) { Start-Sleep 10 }
        Eng A @("deposit", $k) | Out-Null
        Check ((State A $k) -eq "LOCKED") "A locked 1000 BCN"
        Until { (State B $k) -eq "FUNDED" } "B sees the confirmed deposit (own view-only wallet)"
        Eng B @("paid", $k, "test-tx-$n") | Out-Null
        Until { (State A $k) -eq "PAID" } "A sees 'paid'" 120
        $b0 = Bal 9472
        if ($n -eq 1) { Eng A @("release", $k) | Out-Null }
        else {
            Eng B @("dispute", $k, "stand test: paid, seller silent") | Out-Null
            $t = Get-Content "$Data\B\trades\$k.json" -Raw -Encoding UTF8 | ConvertFrom-Json
            $arb = $t.arb.name -replace "test-", ""; Start-Sleep 30
            $res = Arb "python3 -I /opt/bcn-p2p-test/bcnp2p.py -d /var/lib/bcn-p2p-test/$arb resolve $($t.trade_id.Substring(0, 12)) buyer --note stand-test"
            Check ("$res" -match "resolved for the buyer") "the stand arbitrator $arb decides for the buyer"
        }
        Until { (State B $k) -eq "CLAIMABLE" } "B can claim" 120
        Eng B @("claim", $k) | Out-Null
        Check ((State B $k) -eq "DONE") "B claimed"
        $t0 = Get-Date; while (((Bal 9472) - $b0 -lt 999) -and ((Get-Date) - $t0).TotalSeconds -lt 900) { Start-Sleep 5 }
        $got = (Bal 9472) - $b0; Check ($got -gt 999.9) "B received $got BCN"
    }
} finally { foreach ($p in $procs) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
