# TEST ONLY. Power cut test of the console engine: worker.py runs in the Ubuntu Hyper-V VM, this script switches the
# VM off hard (Stop-VM -TurnOff = power cable pulled) at a random moment, starts it again and runs check.py. Needs the
# user in "Hyper-V Administrators".
param([string]$VmName = "Ubuntu-26.04.1", [int]$Rounds = 30, [string]$User = $env:BCNP2P_VM_USER)
$ErrorActionPreference = "Continue"; $good = $true; $rnd = New-Object Random
function Ip { $mac = (Get-VMNetworkAdapter -VMName $VmName).MacAddress -replace '(..)(?!$)', '$1-'; (Get-NetNeighbor -LinkLayerAddress $mac -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -match '^\d+\.' } | Select-Object -First 1).IPAddress }
function Up { for ($i = 0; $i -lt 60; $i++) { $ip = Ip; if ($ip) { $o = & ssh -n -o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new "$User@$ip" "echo up" 2>$null; if ($o -eq "up") { return $ip } }; Start-Sleep 3 }; $null }
function V($ip, $c) { & ssh -n -o BatchMode=yes -o ConnectTimeout=10 "$User@$ip" $c }
if ((Get-VM $VmName).State -ne "Running") { Start-VM $VmName }
$ip = Up; if (-not $ip) { throw "VM does not answer" }
V $ip "rm -rf ~/pcut; mkdir ~/pcut" | Out-Null
& scp -q -o BatchMode=yes "$PSScriptRoot\worker.py" "$PSScriptRoot\check.py" "$PSScriptRoot\..\bcnp2p.py" "$PSScriptRoot\..\nostr.py" "${User}@${ip}:pcut/"
V $ip "sync" | Out-Null   # files copied but not yet on disk come back as zeros after a power cut
$total = @{ trades = 0; sends = 0; lns = 0 }
for ($r = 1; $r -le $Rounds; $r++) {
    V $ip "cd ~/pcut && (setsid nohup python3 -I worker.py > worker.log 2>&1 < /dev/null &)" | Out-Null
    $s = 5 + $rnd.Next(0, 35); Start-Sleep $s
    Stop-VM $VmName -TurnOff -Force -WarningAction SilentlyContinue; Start-Sleep 2; Start-VM $VmName
    $ip = Up; if (-not $ip) { Write-Host "   [FAIL] round $r : the VM did not come back"; $good = $false; break }
    $j = (V $ip "cd ~/pcut && python3 -I check.py") | ConvertFrom-Json
    $total.trades = $j.trades; $total.sends = $j.sends; $total.lns = $j.locked_not_sent
    $line = "round {0,2}: cut after {1,2} s; trades {2}, sends {3}, LOCKED not sent {4}" -f $r, $s, $j.trades, $j.sends, $j.locked_not_sent
    if (@($j.bad).Count -gt 0) { $good = $false; Write-Host "   [FAIL] $line"; $j.bad | ForEach-Object { Write-Host "          $_" } } else { Write-Host "   [ok] $line" }
}
Write-Host "=== $($total.trades) trades, $($total.sends) deposits sent, $($total.lns) LOCKED whose coins never went (cut between save and send)"
Write-Host ("=== RESULT: " + $(if ($good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
