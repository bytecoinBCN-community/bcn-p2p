# Crashes: the engine killed in the middle of a deposit, cut or missing files, walletd that never answers.
# Fake walletd on 127.0.0.1:19557, dead relay. TEST ONLY.
param([int]$Kills = 25)
$ErrorActionPreference = "Stop"; $script:good = $true
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$d = "$env:TEMP\bcnp2p-crash"; $k = "ab" * 16; $log = "$env:TEMP\bcnp2p-crash-rpc.txt"; $exe = "$PSScriptRoot\dist\BCNP2P.exe"
$serve = { param($log, $secs, $hang)
    $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:19557/"); $l.Start(); $end = (Get-Date).AddSeconds($secs)
    while ((Get-Date) -lt $end) { $ar = $l.BeginGetContext($null, $null); while (-not $ar.AsyncWaitHandle.WaitOne(200)) { if ((Get-Date) -ge $end) { $l.Close(); return } }
        $c = $l.EndGetContext($ar); $q = (New-Object IO.StreamReader $c.Request.InputStream).ReadToEnd(); $m = [regex]::Match($q, '"method":"(\w+)"').Groups[1].Value
        if ($m -eq "create_transaction") { Start-Sleep -Milliseconds 300 }
        if ($m -eq "send_transaction") { [IO.File]::AppendAllText($log, "send`n"); Start-Sleep -Milliseconds $(if ($hang) { 130000 } else { 600 }) }
        $a = switch ($m) { "get_balance" { '"result":{"spendable":999999999999,"locked_or_unconfirmed":0}' } "get_addresses" { '"result":{"addresses":["bcnZfake"]}' } "get_status" { '"result":{"top_block_height":170}' }
            "create_transaction" { "`"result`":{`"binary_transaction`":`"00`",`"transaction`":{`"hash`":`"$('d' * 64)`",`"fee`":158000}}" } "send_transaction" { '"result":{"send_result":"broadcast"}' } default { '"error":{"code":-1,"message":"x"}' } }
        try { $o = [Text.Encoding]::UTF8.GetBytes("{`"id`":1,`"jsonrpc`":`"2.0`",$a}"); $c.Response.OutputStream.Write($o, 0, $o.Length); $c.Response.Close() } catch { } } }
function Fresh { if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"nostr_sk`":`"$("03" * 32)`",`"net`":`"test`",`"language`":`"en`",`"relays`":[`"ws://127.0.0.1:9`"],`"node`":`"127.0.0.1:19557`",`"walletd`":`"http://127.0.0.1:19557`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}") }
function Put($state = "READY") { Get-ChildItem "$d\trades" | Remove-Item -Force
    [IO.File]::WriteAllText("$d\trades\$k.json", "{`"key`":`"$k`",`"offer_id`":`"$k`",`"role`":`"maker`",`"side`":`"seller`",`"state`":`"$state`",`"last_state`":`"$state`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"bcnZescrow`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("01" * 32)`",`"peer_pk`":`"79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798`",`"trade_id`":`"$("5" * 64)`",`"created`":1795600000}") }
function Get-Tr { $p = "$d\trades\$k.json"; if (Test-Path $p) { try { return (Get-Content $p -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { } }; $null }
function Eng($a) { Start-Process $exe -ArgumentList "--data `"$d`" --engine $a" -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt"; [string](Get-Content "$d\o.txt" -Raw) }
function Status { [string](Eng "status") }
function Sends { @(Get-Content $log -ErrorAction SilentlyContinue).Count }

Write-Host "=== 1. the engine killed at a random moment of a deposit, $Kills times"
if (Test-Path $log) { Remove-Item $log }
$job = Start-Job $serve -ArgumentList $log, 900, $false; Start-Sleep 3; Fresh
$rnd = New-Object Random 7; $bad = 0; $hit = @{}
for ($i = 0; $i -lt $Kills; $i++) {
    Put; if (Test-Path $log) { Remove-Item $log }
    $ms = 150 + $rnd.Next(0, 2600)
    $p = Start-Process $exe -ArgumentList "--data `"$d`" --engine deposit $k" -PassThru -WindowStyle Hidden
    Start-Sleep -Milliseconds $ms; if (-not $p.HasExited) { $p.Kill() }; $p.WaitForExit()
    $t = Get-Tr; $s = Sends; $st = if ($t) { $t.state } else { "MISSING" }; $hit["$st/$s"] = 1 + [int]$hit["$st/$s"]
    if (-not $t -or ($s -gt 0 -and $st -ne "LOCKED")) { $bad++; Write-Host "     kill at $ms ms: state $st, $s send" }
    if ($st -eq "READY") { [void](Eng "deposit $k"); if ((Sends) -ne 1 -or (Get-Tr).state -ne "LOCKED") { $bad++; Write-Host "     after kill at $ms ms the repeated deposit: $((Get-Tr).state), $(Sends) send" } }
    elseif ($st -eq "LOCKED") { [void](Eng "deposit $k"); if ((Sends) -gt 1) { $bad++; Write-Host "     kill at $ms ms: a second deposit went out" } }
}
Stop-Job $job; Remove-Job $job -Force
Write-Host "     seen (state/sends after the kill): $(($hit.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name) x$($_.Value)" }) -join ', ')"
Check ($bad -eq 0) "never sent without LOCKED, never sent twice, the file always readable"
Check ($hit.Keys -match "^READY/0" -and $hit.Keys -match "^LOCKED/1") "kills landed both before and after the send"

Write-Host "=== 2. files left by a crash"
Fresh; Put "LOCKED"; Move-Item "$d\trades\$k.json" "$d\trades\$k.json.tmp"
Check ((Status) -match "LOCKED") "only .json.tmp (old version crashed between delete and rename): the trade is shown"
Put "LOCKED"; Copy-Item "$d\trades\$k.json" "$d\trades\$k.json.bak"; [IO.File]::WriteAllText("$d\trades\$k.json", '{"key":"' + $k + '","sta')
Check ((Status) -match "LOCKED") "cut .json with a .bak: the trade is read from the copy"
Put "LOCKED"; [void](Eng "sync"); Check ((Test-Path "$d\trades\$k.json.bak") -and -not (Test-Path "$d\trades\$k.json.tmp")) "a save keeps the previous version as .bak, no .tmp left"
$me = (Eng "whoami").Trim()
Copy-Item "$d\settings.json" "$d\settings.json.bak"; [IO.File]::WriteAllText("$d\settings.json", '{"nostr_')
Check ((Eng "whoami").Trim() -eq $me -and $me -match "nostr") "cut settings.json: the same keys, read from the copy"
Remove-Item "$d\settings.json*"; [IO.File]::WriteAllText("$d\settings.json", '{"nostr_')
[void](Eng "status"); Check (@(Get-ChildItem "$d\settings.json.broken-*").Count -eq 1) "unreadable settings without a copy: kept aside, not written over"

Write-Host "=== 3. walletd takes the deposit and never answers (2 min)"
if (Test-Path $log) { Remove-Item $log }
$job = Start-Job $serve -ArgumentList $log, 200, $true; Start-Sleep 3; Fresh; Put
$o = Eng "deposit $k"; $t = Get-Tr
Check ($t.state -eq "LOCKED" -and "$($t.log)" -match "no answer from walletd") "stays LOCKED with 'check the wallet': $($o.Trim())"
$o = Eng "deposit $k"; Check ((Sends) -eq 1) "the deposit is not offered again"
Stop-Job $job; Remove-Job $job -Force
Remove-Item -Recurse -Force $d; Remove-Item $log -ErrorAction SilentlyContinue
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
