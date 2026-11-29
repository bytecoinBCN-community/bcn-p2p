# Time: a clock off from the network's, an offer past its 24 hours, a party silent for days. The app's clock is moved
# with BCNP2P_TIME_SHIFT (Windows' clock is not touched). Uses the public TEST stand's node and relay. TEST ONLY.
param([string]$Node = "https://p2p-test.bytecoin.community:443", [string]$Relay = "wss://p2p-test.bytecoin.community/relay")
$ErrorActionPreference = "Stop"; $script:good = $true
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$d = "$env:TEMP\bcnp2p-time"; $exe = "$PSScriptRoot\dist\BCNP2P.exe"
function Fresh($relay = $Relay) { if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"nostr_sk`":`"$("05" * 32)`",`"net`":`"test`",`"language`":`"en`",`"relays`":[`"$relay`"],`"node`":`"$Node`",`"walletd`":`"http://127.0.0.1:9`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}") }
function Eng($a, $shift = "") { $env:BCNP2P_TIME_SHIFT = $shift; try { Start-Process $exe -ArgumentList "--data `"$d`" --engine $a" -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt" } finally { Remove-Item Env:BCNP2P_TIME_SHIFT -ErrorAction SilentlyContinue }; [string](Get-Content "$d\o.txt" -Raw) }
function Skew($shift) { $o = Eng "clock" $shift; [long]([regex]::Match($o, "skew (-?\d+)").Groups[1].Value) }
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); $pk = "79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798"
function Put($key, $state, $created, $x = "") { [IO.File]::WriteAllText("$d\trades\$key.json", "{`"key`":`"$key`",`"offer_id`":`"$key`",`"role`":`"maker`",`"side`":`"seller`",`"state`":`"$state`",`"last_state`":`"$state`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"bcnZescrow`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("0" + $key.Substring(0,1) * 63)`",`"peer_pk`":`"$pk`",`"trade_id`":`"$("7" * 64)`",`"created`":$created$x}") }
function Get-Tr($key) { Get-Content "$d\trades\$key.json" -Raw | ConvertFrom-Json }

Write-Host "=== 1. the clock against the network (node's Date header)"
Fresh
foreach ($x in @("", 0, 120), @("+2d", 172800, 120), @("-40m", -2400, 120), @("+5m", 300, 120)) {
    $s = Skew $x[0]; Check ([math]::Abs($s - $x[1]) -le $x[2]) "shift '$($x[0])': measured $s s (expected about $($x[1]))" }

Write-Host "=== 2. publishing with a wrong clock is stopped with the reason"
foreach ($sh in "+2d", "-40m") {
    $o = Eng "offer sell 1000 BTC 0.01 tb1qw508d6qejxtdg4y5r3zarvary0c5xw7kxpjzsx" $sh
    Check ($o -match "error: clock -?\d+" -and @(Get-ChildItem "$d\trades").Count -eq 0) "clock $sh : refused, nothing published ($($o.Trim()))" }

Write-Host "=== 3. an own offer nobody took in 24 hours (no relay needed)"
Fresh "ws://127.0.0.1:9"
Put ("e1" * 16) "OFFER" ($now - 25 * 3600); Put ("e2" * 16) "OFFER" ($now - 3600)
[void](Eng "sync")
Check ((Get-Tr ("e1" * 16)).state -eq "EXPIRED") "25 h old: EXPIRED"
Check ((Get-Tr ("e2" * 16)).state -eq "OFFER") "1 h old: still open"
[void](Eng "sync" "+24h"); Check ((Get-Tr ("e2" * 16)).state -eq "EXPIRED") "the same offer with the clock 24 h later: EXPIRED"

Write-Host "=== 4. the other side silent for days: the last message is published again (stand relay)"
Fresh
$msg = "{\`"t\`":\`"locked\`",\`"txid\`":\`"$('d' * 64)\`",\`"offer\`":\`"$('f1' * 16)\`",\`"trade\`":\`"$('7' * 64)\`"}"
Put ("f1" * 16) "LOCKED" ($now - 5 * 86400) ",`"sent`":{`"$pk`":{`"msg`":`"$msg`",`"at`":$($now - 4 * 86400)}}"
Put ("f2" * 16) "LOCKED" ($now - 2 * 86400) ",`"sent`":{`"$pk`":{`"msg`":`"$msg`",`"at`":$($now - 1 * 86400)}}"
Put ("f3" * 16) "DONE" ($now - 9 * 86400) ",`"sent`":{`"$pk`":{`"msg`":`"$msg`",`"at`":$($now - 8 * 86400)}}"
[void](Eng "sync")
$a = Get-Tr ("f1" * 16); Check ("$($a.log)" -match "published again" -and $a.sent.$pk.at -ge $now) "silent 4 days: published again, time renewed"
Check (-not ("$((Get-Tr ("f2" * 16)).log)" -match "published again")) "silent 1 day: not yet"
Check (-not ("$((Get-Tr ("f3" * 16)).log)" -match "published again")) "finished trade: never"
[void](Eng "sync"); Check (@((Get-Tr ("f1" * 16)).log | Where-Object { $_ -match "published again" }).Count -eq 1) "the next sync does not repeat it again"
Remove-Item -Recurse -Force $d
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
