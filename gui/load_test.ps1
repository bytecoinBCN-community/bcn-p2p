# Load. A: the window with 2000 trades (CPU, memory, handles, how fast a click answers). B: a relay that cuts every
# answer at 100 records (a copy of the stand relay on the VPS, port 7450, not the public one): 350 messages to one
# trade and 250 offers must all be read. TEST ONLY.
param([string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY, [int]$Trades = 2000, [int]$Minutes = 5, [switch]$SkipA, [switch]$SkipB)
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$d = "$env:TEMP\bcnp2p-load"; $exe = "$env:TEMP\bcnp2p-load-exe\BCNP2P.exe"
New-Item -ItemType Directory -Force (Split-Path $exe) | Out-Null; Copy-Item "$PSScriptRoot\dist\BCNP2P.exe" $exe -Force
function Fresh($relay) { if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"nostr_sk`":`"$("08" * 32)`",`"net`":`"test`",`"language`":`"uk`",`"relays`":[`"$relay`"],`"node`":`"127.0.0.1:9`",`"walletd`":`"http://127.0.0.1:9`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}") }
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); $pk = "79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798"
function Put($key, $state, $side, $created, $x = "") { [IO.File]::WriteAllText("$d\trades\$key.json", "{`"key`":`"$key`",`"offer_id`":`"$key`",`"role`":`"taker`",`"side`":`"$side`",`"state`":`"$state`",`"last_state`":`"$state`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"bcnZescrow`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("0a" * 32)`",`"peer_pk`":`"$pk`",`"trade_id`":`"$("7" * 64)`",`"created`":$created$x}") }

if (-not $SkipA) {
Write-Host "=== A. the window with $Trades trades, $Minutes min"
Fresh "ws://127.0.0.1:9"
$states = "DONE", "DONE", "DONE", "CLOSED", "EXPIRED", "FUNDED", "PAID", "LOCKED", "DISPUTE"
for ($i = 0; $i -lt $Trades; $i++) { $st = $states[$i % $states.Count]; Put ("{0:x32}" -f $i).Replace(" ", "0") $st $(if ($i % 2) { "buyer" } else { "seller" }) ($now - $i * 600) ",`"times`":{`"TAKEN`":$($now - $i * 600 + 60),`"$st`":$($now - $i * 600 + 3000)},`"chat`":[{`"in`":true,`"text`":`"hello $i`",`"at`":$now}]" }
$env:BCNP2P_PAGE = "1"; $sw = [Diagnostics.Stopwatch]::StartNew(); $p = Start-Process $exe -ArgumentList "--data `"$d`"" -PassThru; Remove-Item Env:BCNP2P_PAGE
$root = $null; while (-not $root -and $sw.Elapsed.TotalSeconds -lt 120) { Start-Sleep -Milliseconds 300; $p.Refresh(); if ($p.MainWindowHandle -ne 0) { $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$p.MainWindowHandle) } }
$sw2 = [Diagnostics.Stopwatch]::StartNew(); $ok = $false
while (-not $ok -and $sw2.Elapsed.TotalSeconds -lt 120) { try { $ok = [bool]$root.FindFirst("Descendants", (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, "Активні"))) } catch { }; if (-not $ok) { Start-Sleep -Milliseconds 300 } }
Check ($sw.Elapsed.TotalSeconds -lt 20) "the window shows its trades in $([math]::Round($sw.Elapsed.TotalSeconds, 1)) s"
Start-Sleep 20; $p.Refresh(); $cpu0 = $p.TotalProcessorTime.TotalSeconds; $mem0 = $p.PrivateMemorySize64 / 1MB; $h0 = $p.HandleCount
# the filter "All": the list grows to every trade
$all = $root.FindFirst("Descendants", (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, "Усі")))
$sw3 = [Diagnostics.Stopwatch]::StartNew(); $all.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
$seen = $false; while (-not $seen -and $sw3.Elapsed.TotalSeconds -lt 60) { try { $seen = [bool]$root.FindFirst("Descendants", (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, "Купівля 1 000 BCN за 0.01 BTC"))) } catch { }; if (-not $seen) { Start-Sleep -Milliseconds 200 } }
Check ($sw3.Elapsed.TotalSeconds -lt 5) "'All' answers in $([math]::Round($sw3.Elapsed.TotalSeconds, 1)) s"
Start-Sleep ($Minutes * 60); $p.Refresh()
$cpu = ($p.TotalProcessorTime.TotalSeconds - $cpu0) / ($Minutes * 60) / [Environment]::ProcessorCount * 100
$mem = $p.PrivateMemorySize64 / 1MB; $h = $p.HandleCount
Write-Host ("     memory {0:N0} -> {1:N0} MB, handles {2} -> {3}, CPU {4:N1}% of the machine while idle" -f $mem0, $mem, $h0, $h, $cpu)
Check ($cpu -lt 10) "idle CPU below 10% of the machine ($([math]::Round($cpu, 1))%)"
Check ($mem - $mem0 -lt 150 -and $h - $h0 -lt 500) "no memory or handle growth worth a leak"
[void]$p.CloseMainWindow(); if (-not $p.WaitForExit(15000)) { $p.Kill() }
}

if ($SkipB) { Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" })); return }
Write-Host "=== B. a relay that cuts every answer at 100 records"
$vd = "/tmp/bcnp2p-relay7450"
& ssh -n -o BatchMode=yes -i $Key $Vps "pkill -u bcnp2ptest -f 'relay.py 7450'; sleep 1; rm -rf $vd; mkdir $vd; sed 's/= 300, 8, 4, 2000/= 300, 8, 4, 100/' /opt/bcn-p2p-test/relay_public.py > $vd/relay.py; cp /opt/bcn-p2p-test/nostr.py $vd/; chown -R bcnp2ptest $vd; runuser -u bcnp2ptest -- bash -c 'cd $vd; setsid nohup python3 -I relay.py 7450 $vd/relay.json > relay.log 2>&1 &'; sleep 2; grep -c '= 300, 8, 4, 100' $vd/relay.py; cat $vd/relay.log"
$tsk = -join ((1..32) | ForEach-Object { "{0:x2}" -f (Get-Random -Max 256) }); $psk = -join ((1..32) | ForEach-Object { "{0:x2}" -f (Get-Random -Max 256) })
$py = @"
import sys, os, time, json; sys.path.insert(0, '$vd'); import nostr
R = ['ws://127.0.0.1:7450']; tpk, ppk = nostr.pubkey('$tsk'), nostr.pubkey('$psk'); n = 0
for i in range(350):
    n += nostr.publish(R, nostr.gift_wrap('$psk', tpk, 14, 'load %d' % i, tags=[['p', tpk]]))
m = 0; now = int(time.time())
for i in range(250):
    sk = os.urandom(32).hex(); nm = os.urandom(32).hex(); amt = str(1000 + i)
    tags = [['d', os.urandom(16).hex()], ['k', 'sell'], ['f', 'BTC'], ['s', 'pending'], ['amt', amt], ['fa', '0.01'], ['pm', 'BTC'], ['network', 'test'], ['layer', 'onchain'], ['y', 'bcn-p2p'], ['z', 'order'], ['proto', 'escrow'], ['pv', '2'], ['mc', __import__('hashlib').sha256(bytes.fromhex(nm)).hexdigest()], ['expiration', str(now + 3600)]]
    m += nostr.publish(R, nostr.make_event(sk, 38383, '', tags))
print(ppk, n, m)
"@
$r = ($py | & ssh -T -o BatchMode=yes -i $Key $Vps "sed '1s/^\xEF\xBB\xBF//' | tr -d '\r' | runuser -u bcnp2ptest -- python3 -I -") -split " "
Check ([int]$r[1] -eq 350 -and [int]$r[2] -eq 250) "put on the relay: $($r[1]) messages to one trade, $($r[2]) offers"
$tun = $null; for ($i = 0; $i -lt 6 -and -not (Get-NetTCPConnection -LocalPort 17450 -State Listen -ErrorAction SilentlyContinue); $i++) { if ($tun) { Stop-Process -Id $tun.Id -Force -ErrorAction SilentlyContinue }; $tun = Start-Process ssh -ArgumentList "-N -o BatchMode=yes -o ConnectTimeout=20 -o ExitOnForwardFailure=yes -i `"$Key`" -L 17450:127.0.0.1:7450 $Vps" -WindowStyle Hidden -PassThru; for ($w = 0; $w -lt 25 -and -not (Get-NetTCPConnection -LocalPort 17450 -State Listen -ErrorAction SilentlyContinue); $w++) { Start-Sleep 1 } }
Check ([bool](Get-NetTCPConnection -LocalPort 17450 -State Listen -ErrorAction SilentlyContinue)) "tunnel to the test relay is up"
try {
    foreach ($x in @(@($exe, "this build"), @("$env:TEMP\bcnp2p-old\BCNP2P-0.1.0-test-win-portable\BCNP2P.exe", "the 0.1.0 archive"))) {
        if (-not (Test-Path $x[0])) { continue }
        Fresh "ws://127.0.0.1:17450"; Put ("cc" * 16) "FUNDED" "buyer" ($now - 3600) ""
        $j = Get-Content "$d\trades\$("cc" * 16).json" -Raw; [IO.File]::WriteAllText("$d\trades\$("cc" * 16).json", $j.Replace("$("0a" * 32)", $tsk).Replace($pk, $r[0]))
        Start-Process $x[0] -ArgumentList "--data `"$d`" --engine sync" -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt"
        $c0 = (Get-Content "$d\trades\$("cc" * 16).json" -Raw | ConvertFrom-Json).chat; $chat = if ($c0) { @($c0).Count } else { 0 }
        Start-Process $x[0] -ArgumentList "--data `"$d`" --engine offers" -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt"
        $offs = @(Get-Content "$d\o.txt" | Where-Object { $_ -match " sell \d+ BCN" }).Count
        if ($x[1] -eq "this build") { Check ($chat -eq 350 -and $offs -eq 250) "$($x[1]): read $chat of 350 messages, $offs of 250 offers" }
        else { Write-Host "     $($x[1]) (for comparison): read $chat of 350 messages, $offs of 250 offers" }
    }
} finally {
    Stop-Process -Id $tun.Id -Force -ErrorAction SilentlyContinue
    & ssh -n -o BatchMode=yes -i $Key $Vps "pkill -u bcnp2ptest -f 'relay.py 7450'; sleep 1; rm -rf $vd" | Out-Null
}
Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))