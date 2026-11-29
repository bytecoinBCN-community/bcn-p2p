# TEST ONLY. The escrow key phase (offer -> take -> arbitrator -> joint key) N times through the same path where
# net_test once stalled for 6 minutes: SSH tunnel to the stand + obj\FaultProxy.exe in "pass". No coins are needed.
param([int]$N = 25, [string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY)
$ErrorActionPreference = "Continue"; $procs = @(); $Data = "$env:TEMP\bcnp2p-escrep"; $Bin = "$PSScriptRoot\node"
function Eng($who, [string[]]$a) {
    Start-Process "$Data\BCNP2P.exe" -ArgumentList (@("--data", "`"$Data\$who`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -Wait -NoNewWindow -RedirectStandardOutput "$Data\out-$who.txt" | Out-Null
    [string](Get-Content "$Data\out-$who.txt" -Raw -Encoding UTF8)
}
function State($who, $k) { foreach ($l in ((Eng $who @("status")) -split "`r?`n")) { if ($l.StartsWith($k.Substring(0, 12))) { return ($l -split "\s+")[3] } }; "" }
$res = @()
try {
    Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data | Out-Null
    Copy-Item "$PSScriptRoot\dist\BCNP2P.exe" $Data
    [IO.File]::WriteAllText("$Data\arbiters.json", ((& ssh -n -T -o BatchMode=yes -i $Key $Vps "cat /var/lib/bcn-p2p-test/arbiters.json") -join "`n"))
    $procs += Start-Process ssh -ArgumentList "-N -o BatchMode=yes -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -i `"$Key`" -L 17447:127.0.0.1:7447 $Vps" -WindowStyle Hidden -PassThru
    [IO.File]::WriteAllText("$Data\relay.mode", "pass")
    $procs += Start-Process "$PSScriptRoot\obj\FaultProxy.exe" -ArgumentList "27447 127.0.0.1 17447 `"$Data\relay.mode`"" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Data\proxy.log"
    Start-Sleep 5
    foreach ($w in "A", "B") { Eng $w @("setup", "ws://127.0.0.1:27447", "https://p2p-test.bytecoin.community:443", "http://127.0.0.1:9", $Bin, "$Data\arbiters.json") | Out-Null }
    for ($i = 1; $i -le $N; $i++) {
        $o = Eng A @("offer", "sell", "1000", "BTC", "0.01", "tb1qescrep"); $k = (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
        if (-not $k) { Write-Host "   [FAIL] round $i : no offer: $o"; $res += "noffer"; continue }
        $seen = $false; for ($w = 0; $w -lt 12 -and -not $seen; $w++) { $seen = (Eng B @("offers")) -match $k.Substring(0, 12); if (-not $seen) { Start-Sleep 5 } }
        $t0 = Get-Date; [void](Eng B @("take", $k.Substring(0, 10)))
        $ok = $false; while (-not $ok -and ((Get-Date) - $t0).TotalSeconds -lt 400) { [void](Eng A @("sync")); [void](Eng B @("sync")); $ok = (State A $k) -eq "READY" -and (State B $k) -eq "READY"; if (-not $ok) { Start-Sleep 3 } }
        $sec = [int]((Get-Date) - $t0).TotalSeconds
        $arb = [regex]::Match((Get-Content "$Data\A\trades\$k.json" -Raw), '"name":"(test-arb\d)"').Groups[1].Value
        if ($ok) { Write-Host ("   [ok] round {0,2}: escrow key ready in {1,3} s ({2})" -f $i, $sec, $arb); $res += $sec }
        else {
            Write-Host ("   [FAIL] round {0,2}: not ready in 400 s ({1}); A {2}, B {3}" -f $i, $arb, (State A $k), (State B $k)); $res += "stall"
            Copy-Item "$Data\A\trades\$k.json", "$Data\B\trades\$k.json" -Destination "$Data\stall-$i-" -ErrorAction SilentlyContinue
            foreach ($w in "A", "B") { Copy-Item "$Data\$w\trades\$k.json" "$Data\stall-$i-$w.json"; Copy-Item "$Data\$w\seen.json" "$Data\stall-$i-$w-seen.json" -ErrorAction SilentlyContinue }
        }
    }
} finally { foreach ($p in $procs) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
$okn = @($res | Where-Object { $_ -is [int] }); $st = @($res | Where-Object { $_ -eq "stall" }).Count
Write-Host ("=== {0} of {1} ready; times {2}-{3} s, median {4} s; stalls: {5} (kept in {6})" -f $okn.Count, $N, ($okn | Measure-Object -Minimum).Minimum, ($okn | Measure-Object -Maximum).Maximum, ($okn | Sort-Object)[[int]($okn.Count / 2)], $st, $Data)
Write-Host ("=== RESULT: " + $(if ($okn.Count -eq $N) { "ALL OK" } else { "SOME ROUNDS STALLED" }))
