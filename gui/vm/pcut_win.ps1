# TEST ONLY. Power cut test of the Windows app: PcutWorker.exe runs in the VM "BCNP2P-PCUT" (deposits through the
# real BCNP2P.exe engine), this script switches the VM off hard (Stop-VM -TurnOff = cable pulled) at a random
# moment, starts it again and checks, inside the VM, what the app sees. Needs "Hyper-V Administrators".
param([string]$Name = "BCNP2P-PCUT", [int]$Rounds = 30, [switch]$Setup)
$ErrorActionPreference = "Continue"; $good = $true; $rnd = New-Object Random
$gui = Split-Path $PSScriptRoot
$cred = New-Object Management.Automation.PSCredential("tester", (ConvertTo-SecureString (Get-Content "C:\VMs\win\tester-password.txt" -Raw).Trim() -AsPlainText -Force))
function Session { for ($i = 0; $i -lt 100; $i++) { try { return New-PSSession -VMName $Name -Credential $cred -ErrorAction Stop } catch { Start-Sleep 3 } }; $null }

$check = {
    $d = "C:\pcut"; $bad = @()
    $sends = @(); if (Test-Path "$d\sends.log") { $sends = @(Get-Content "$d\sends.log" | Where-Object { $_ } | ForEach-Object { $_.Replace("bcnZescrow", "") }) }
    $st = & "$d\BCNP2P.exe" --data "$d\data" --engine status | Out-String
    $states = @{}; foreach ($l in ($st -split "`r?`n")) { if ($l -match "^([0-9a-f]{12})\s+\S+\s+\S+\s+(\S+)") { $states[$Matches[1]] = $Matches[2] } }
    $files = @(Get-ChildItem "$d\data\trades" -Filter *.json -ErrorAction SilentlyContinue).Count
    if ($states.Count -ne $files) { $bad += "the app sees $($states.Count) trades of $files files" }
    foreach ($k in $sends) { $s = $states[$k.Substring(0, 12)]; if (-not $s) { $bad += "coins sent for $($k.Substring(0,12)), the app has no trade" } elseif ($s -ne "LOCKED") { $bad += "coins sent for $($k.Substring(0,12)), trade is $s" } }
    if (@($sends).Count -ne @($sends | Select-Object -Unique).Count) { $bad += "a deposit was sent twice" }
    $who = (& "$d\BCNP2P.exe" --data "$d\data" --engine whoami | Out-String).Trim()
    if ($who -notmatch '"nostr"') { $bad += "whoami: $who" }
    elseif (Test-Path "$d\id.txt") { if ((Get-Content "$d\id.txt" -Raw).Trim() -ne $who) { $bad += "the profile's keys changed" } }
    else { $f = [IO.File]::Open("$d\id.txt", "Create"); $b = [Text.Encoding]::UTF8.GetBytes($who); $f.Write($b, 0, $b.Length); $f.Flush($true); $f.Close() }
    $sy = & "$d\BCNP2P.exe" --data "$d\data" --engine sync | Out-String
    if ($sy -match "error:") { $bad += "sync: $($sy.Trim())" }
    [pscustomobject]@{ trades = $states.Count; sends = @($sends).Count; broken = @(Get-ChildItem "$d\data" -Recurse -Filter "*.broken-*").Count; bad = $bad }
}

if ((Get-VM $Name).State -ne "Running") { Start-VM $Name }
$s = Session; if (-not $s) { throw "no PowerShell Direct session" }
if ($Setup) {
    Invoke-Command -Session $s { if (Test-Path C:\pcut) { Remove-Item -Recurse -Force C:\pcut }; New-Item -ItemType Directory C:\pcut\node | Out-Null }
    Copy-Item "$gui\dist\BCNP2P.exe", "$gui\obj\PcutWorker.exe" -Destination C:\pcut -ToSession $s
    Copy-Item "$gui\node\walletd.exe", "$gui\node\bcn-escrow.exe" -Destination C:\pcut\node -ToSession $s
    $pw = $cred.GetNetworkCredential().Password
    Invoke-Command -Session $s -ArgumentList $pw {
        param($pw)
        schtasks /create /tn pcut /tr "C:\pcut\PcutWorker.exe C:\pcut" /sc onlogon /ru tester /rp $pw /rl highest /f | Out-Null
        Write-VolumeCache C   # copied files on the disk before the first cut
        Get-ChildItem C:\pcut -Recurse | Measure-Object | Select-Object -ExpandProperty Count
    }
}
Remove-PSSession $s
$tot = $null; $prev = $null
for ($r = 1; $r -le $Rounds; $r++) {
    $s = Session; if (-not $s) { Write-Host "   [FAIL] round $r : no session"; $good = $false; break }
    Invoke-Command -Session $s { schtasks /run /tn pcut | Out-Null }; Remove-PSSession $s
    $sec = 8 + $rnd.Next(0, 32); Start-Sleep $sec
    Stop-VM $Name -TurnOff -Force -WarningAction SilentlyContinue; Start-Sleep 2; Start-VM $Name
    $s = Session; if (-not $s) { Write-Host "   [FAIL] round $r : the VM did not come back"; $good = $false; break }
    Start-Sleep 5; $j = Invoke-Command -Session $s $check; Remove-PSSession $s; $tot = $j
    $line = "round {0,2}: cut after {1,2} s; trades {2}, sends {3}, settings kept aside {4}" -f $r, $sec, $j.trades, $j.sends, $j.broken
    # a round in which the worker made no new trade checked nothing (seen: the task did not start on battery power)
    if ($prev -ne $null -and $j.trades -le $prev) { $j.bad = @($j.bad) + "no new trade in this round: the worker did not run" }; $prev = $j.trades
    if (@($j.bad).Count -gt 0) { $good = $false; Write-Host "   [FAIL] $line"; $j.bad | Select-Object -First 5 | ForEach-Object { Write-Host "          $_" } } else { Write-Host "   [ok] $line" }
}
Write-Host "=== $($tot.trades) trades, $($tot.sends) deposits sent"
Write-Host ("=== RESULT: " + $(if ($good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
