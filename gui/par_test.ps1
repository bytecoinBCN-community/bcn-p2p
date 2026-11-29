# N plain trades at the same time on the public TEST stand, through one SSH tunnel (relay + node), to load the node,
# the relay and this PC: N x 2 walletd, escrow wallets, engines. Reports how long each took and the VPS load. TEST ONLY.
param([int]$N = 6, [string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY)
$tun = Start-Process ssh -ArgumentList "-N -o BatchMode=yes -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -i `"$Key`" -L 17447:127.0.0.1:7447 -L 19081:127.0.0.1:9081 $Vps" -WindowStyle Hidden -PassThru
for ($w = 0; $w -lt 30 -and -not (Get-NetTCPConnection -LocalPort 19081 -State Listen -ErrorAction SilentlyContinue); $w++) { Start-Sleep 1 }
$t0 = Get-Date; $ps = @()
for ($i = 1; $i -le $N; $i++) {
    $ps += Start-Process powershell -ArgumentList "-NoProfile -File `"$PSScriptRoot\stand_more_test.ps1`" -Case P$i -Relay ws://127.0.0.1:17447 -Node 127.0.0.1:19081" -RedirectStandardOutput "$env:TEMP\par-P$i.out" -RedirectStandardError "$env:TEMP\par-P$i.err" -WindowStyle Hidden -PassThru
    Start-Sleep 20 }
$load = @()
while (@($ps | Where-Object { -not $_.HasExited }).Count -gt 0 -and ((Get-Date) - $t0).TotalMinutes -lt 120) {
    $l = (& ssh -n -o BatchMode=yes -o ConnectTimeout=20 -i $Key $Vps "cat /proc/loadavg; free -m | awk '/Mem/{print `$3}'") -join " "
    $load += "$(Get-Date -Format HH:mm) load/used MB: $l"; Start-Sleep 120 }
Stop-Process -Id $tun.Id -Force -ErrorAction SilentlyContinue
$load | ForEach-Object { Write-Host "   $_" }
for ($i = 1; $i -le $N; $i++) {
    $o = Get-Content "$env:TEMP\par-P$i.out"
    $res = ($o | Where-Object { $_ -match "RESULT" }) -join ""; $got = ($o | Where-Object { $_ -match "received" }) -join ""
    $first = "$($o | Where-Object { $_ -match "^\d\d:\d\d:\d\d" } | Select-Object -First 1)"; if ($first.Length -ge 8) { $first = $first.Substring(0, 8) }
    Write-Host ("   P{0}: {1}  started {2}, {3}" -f $i, $res.Trim(), $first, $got.Trim())
}
Write-Host "   all done in $([int]((Get-Date) - $t0).TotalMinutes) min"