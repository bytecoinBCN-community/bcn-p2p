# A whole trade on the public TEST stand with the network breaking in the middle of each step: relay and node go
# through obj\FaultProxy.exe (drop / hang / slow / cut), over an SSH tunnel to the stand. TEST ONLY.
param([string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY, [string]$Faucet = "https://p2p-test.bytecoin.community/faucet")
$ErrorActionPreference = "Continue"; $script:good = $true; $procs = @()
$Data = "$env:TEMP\bcnp2p-net"; $Bin = "$PSScriptRoot\node"
function Check($c, $what) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $what); if (-not $c) { $script:good = $false } }
function Say($s) { Write-Host "$(Get-Date -Format HH:mm:ss) $s" }
function Mode($which, $m) { [IO.File]::WriteAllText("$Data\$which.mode", $m); Start-Sleep 1; Say "$which -> $m" }
function Eng($who, [string[]]$a) {
    $out = "$Data\out-$who.txt"
    Start-Process "$Data\BCNP2P.exe" -ArgumentList (@("--data", "`"$Data\$who`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -Wait -NoNewWindow -RedirectStandardOutput $out | Out-Null
    $o = Get-Content $out -Raw -Encoding UTF8; if ($o -eq $null) { $o = "" }
    foreach ($l in ($o -split "`r?`n")) { if ($l) { Write-Host "     $who> $l" } }; $o
}
function Timed($who, [string[]]$a) { $sw = [Diagnostics.Stopwatch]::StartNew(); $o = Eng $who $a; $sw.Stop(); @{ o = $o; s = [int]$sw.Elapsed.TotalSeconds } }
function State($who, $k) { foreach ($l in ((Eng $who @("status")) -split "`r?`n")) { if ($l.StartsWith($k.Substring(0, 12))) { return ($l -split "\s+")[3] } }; "" }
function Rpc($port, $m) { (Invoke-RestMethod -Uri "http://127.0.0.1:$port/json_rpc" -Method Post -Body "{`"jsonrpc`":`"2.0`",`"id`":1,`"method`":`"$m`",`"params`":{}}" -ContentType "application/json" -TimeoutSec 20).result }
function Bal($port) { $b = Rpc $port "get_balance"; ($b.spendable + $b.locked_or_unconfirmed) / 1e8 }
function Until([scriptblock]$c, $what, $secs = 1800) {
    $t0 = Get-Date
    while (((Get-Date) - $t0).TotalSeconds -lt $secs) { Eng A @("sync") | Out-Null; Eng B @("sync") | Out-Null; if (& $c) { Check $true $what; return $true }; Start-Sleep 5 }
    Check $false $what; $false
}
function Wallet($name, $port) {
    New-Item -ItemType Directory -Force "$Data\wd-$name" | Out-Null
    $mn = (& "$Bin\walletd.exe" --create-mnemonic | Select-Object -Last 1).Trim()
    $in = "$Data\$name.in"; [IO.File]::WriteAllText($in, "$mn`n`nx`nx`n")
    & cmd /c "`"$Bin\walletd.exe`" --net=test --wallet-file=$Data\$name.wallet --create-wallet --data-folder=$Data\wd-$name < $in" | Out-Null
    [IO.File]::WriteAllText($in, "x`n`n")
    $script:procs += Start-Process "$Bin\walletd.exe" -ArgumentList "--net=test --wallet-file=$Data\$name.wallet --data-folder=$Data\wd-$name --bytecoind-remote-address=127.0.0.1:29081 --walletd-bind-address=127.0.0.1:$port" -RedirectStandardInput $in -RedirectStandardOutput "$Data\$name.log" -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 90; $i++) { try { $a = (Rpc $port "get_addresses").addresses[0]; if ($a) { return $a } } catch { }; Start-Sleep 1 }
}
try {
    Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data | Out-Null
    Copy-Item "$PSScriptRoot\dist\BCNP2P.exe" $Data
    [IO.File]::WriteAllText("$Data\arbiters.json", ((& ssh -n -T -o BatchMode=yes -i $Key $Vps "cat /var/lib/bcn-p2p-test/arbiters.json") -join "`n"))
    $script:procs += Start-Process ssh -ArgumentList "-N -o BatchMode=yes -o ExitOnForwardFailure=yes -i `"$Key`" -L 17447:127.0.0.1:7447 -L 19081:127.0.0.1:9081 $Vps" -WindowStyle Hidden -PassThru
    Mode "relay" "pass"; Mode "node" "pass"
    $script:procs += Start-Process "$PSScriptRoot\obj\FaultProxy.exe" -ArgumentList "27447 127.0.0.1 17447 `"$Data\relay.mode`"" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Data\proxy-relay.log"
    $script:procs += Start-Process "$PSScriptRoot\obj\FaultProxy.exe" -ArgumentList "29081 127.0.0.1 19081 `"$Data\node.mode`"" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Data\proxy-node.log"
    Start-Sleep 5
    Say "=== 0. wallets through the proxy"
    $sa = Wallet "A" 9475; $ba = Wallet "B" 9476; Check ($sa -and $ba) "both walletd run on the node through the proxy"
    foreach ($w in @(@("A", 9475), @("B", 9476))) { Eng $w[0] @("setup", "ws://127.0.0.1:27447", "127.0.0.1:29081", "http://127.0.0.1:$($w[1])", $Bin, "$Data\arbiters.json") | Out-Null }
    $r = Invoke-RestMethod -Uri $Faucet -Method Post -Body "{`"address`":`"$sa`"}" -ContentType "application/json"; Check ($r.sent -eq 3000) "faucet sent $($r.sent)"
    $t0 = Get-Date; while (((Rpc 9475 "get_balance").spendable -lt 1001e8) -and ((Get-Date) - $t0).TotalSeconds -lt 2400) { Start-Sleep 15 }
    $o = Eng A @("offer", "sell", "1000", "BTC", "0.01", "tb1qnettest"); $k = (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
    Start-Sleep 5; Eng B @("take", $k.Substring(0, 10)) | Out-Null
    if (-not (Until { (State A $k) -eq "READY" -and (State B $k) -eq "READY" } "escrow key ready" 400)) { throw "no escrow" }

    Say "=== 1. relay hangs (accepts, never answers): commands must end, not wait for ever"
    Mode "relay" "hang"
    $x = Timed B @("sync"); Check ($x.s -lt 120) "sync ended in $($x.s) s"
    $x = Timed A @("offers"); Check ($x.s -lt 120) "offers ended in $($x.s) s"
    Mode "relay" "pass"

    Say "=== 2. node cable pulled at the deposit"
    Mode "node" "drop"
    $x = Timed A @("deposit", $k); $st = State A $k
    Check ($x.s -lt 300 -and $st -in "READY", "LOCKED") "deposit ended in $($x.s) s, state $st, said: $(($x.o -split "`n" | Select-Object -Last 1).Trim())"
    Mode "node" "pass"; Start-Sleep 20
    if ((State A $k) -eq "READY") { Eng A @("deposit", $k) | Out-Null }
    Check ((State A $k) -eq "LOCKED") "after the node is back: LOCKED"
    if (-not (Until { (State B $k) -eq "FUNDED" } "the buyer sees the confirmed deposit" 2400)) { throw "not funded" }

    Say "=== 3. relay answer cut in the middle at 'paid'"
    Mode "relay" "cut:300"
    $x = Timed B @("paid", $k, "test-net"); Check ((State B $k) -eq "PAID") "buyer PAID in $($x.s) s, the message sent or waiting"
    Mode "relay" "pass"
    Until { (State A $k) -eq "PAID" } "the seller gets 'paid' once the relay is whole" 300 | Out-Null

    Say "=== 4. a slow relay (1.5 s per piece) at the release"
    Mode "relay" "slow:1500"
    $x = Timed A @("release", $k); Check ($x.s -lt 180) "release ended in $($x.s) s"
    $b0 = Bal 9476
    Until { (State B $k) -eq "CLAIMABLE" } "the buyer can claim through the slow relay" 600 | Out-Null
    Mode "relay" "pass"

    Say "=== 5. node hangs at the claim (the escrow wallet cannot sync)"
    Mode "node" "hang"
    $x = Timed B @("claim", $k); Check ($x.s -lt 900 -and (State B $k) -eq "CLAIMABLE") "claim gave up in $($x.s) s, still CLAIMABLE: $(($x.o -split "`n" | Select-Object -Last 1).Trim())"
    $left = @(Get-CimInstance Win32_Process -Filter "Name='walletd.exe'" | Where-Object { $_.CommandLine -match [regex]::Escape("$Data\B\") }).Count
    Check ($left -eq 0) "no escrow walletd left running"
    Mode "node" "pass"; Start-Sleep 20
    $t0 = Get-Date; while ((State B $k) -ne "DONE" -and ((Get-Date) - $t0).TotalSeconds -lt 1200) { Eng B @("claim", $k) | Out-Null; if ((State B $k) -ne "DONE") { Start-Sleep 30 } }
    Check ((State B $k) -eq "DONE") "claimed once the node is back"
    $t0 = Get-Date; while (((Bal 9476) - $b0 -lt 999) -and ((Get-Date) - $t0).TotalSeconds -lt 600) { Start-Sleep 10 }
    if ((Bal 9476) - $b0 -lt 999) {
        # Bytecoin walletd does not recover from a connection that hung (it stays at its block); the app warns after
        # 10 minutes and restarts its own test wallet. The same here, then the balance is read again.
        $h = (Rpc 9476 "get_status").top_block_height; Say "buyer's walletd stands at block $h after the hang: restarting it"
        $wb = $procs | Where-Object { $_.ProcessName -eq "walletd" } | Select-Object -Last 1; Stop-Process -Id $wb.Id -Force; Start-Sleep 2
        [IO.File]::WriteAllText("$Data\B.in", "x`n`n")
        $script:procs += Start-Process "$Bin\walletd.exe" -ArgumentList "--net=test --wallet-file=$Data\B.wallet --data-folder=$Data\wd-B --bytecoind-remote-address=127.0.0.1:29081 --walletd-bind-address=127.0.0.1:9476" -RedirectStandardInput "$Data\B.in" -RedirectStandardOutput "$Data\B2.log" -WindowStyle Hidden -PassThru
        $t0 = Get-Date; while (((Get-Date) - $t0).TotalSeconds -lt 600) { try { if ((Bal 9476) - $b0 -ge 999) { break } } catch { }; Start-Sleep 10 }
    }
    Start-Sleep 20; $got = (Bal 9476) - $b0; Check ($got -gt 999.9 -and $got -le 1000) "the buyer received $got BCN, once"
} catch { Check $false "stopped: $_" }
finally {
    foreach ($p in $procs) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    Get-CimInstance Win32_Process -Filter "Name='walletd.exe'" | Where-Object { $_.CommandLine -match [regex]::Escape($Data) } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
