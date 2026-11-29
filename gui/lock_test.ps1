# Two programs on one data folder, a trade file held by another program, a folder that cannot be written.
# Fake walletd on 127.0.0.1:19558, dead relay. TEST ONLY.
param([int]$Rounds = 10)
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$d = "$env:TEMP\bcnp2p-lock"; $k = "ab" * 16; $log = "$env:TEMP\bcnp2p-lock-rpc.txt"; $exe = "$PSScriptRoot\dist\BCNP2P.exe"
$serve = { param($log, $secs)
    $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:19558/"); $l.Start(); $end = (Get-Date).AddSeconds($secs)
    while ((Get-Date) -lt $end) { $ar = $l.BeginGetContext($null, $null); while (-not $ar.AsyncWaitHandle.WaitOne(200)) { if ((Get-Date) -ge $end) { $l.Close(); return } }
        $c = $l.EndGetContext($ar); $q = (New-Object IO.StreamReader $c.Request.InputStream).ReadToEnd(); $m = [regex]::Match($q, '"method":"(\w+)"').Groups[1].Value
        if ($m -eq "send_transaction") { [IO.File]::AppendAllText($log, "send`n"); Start-Sleep -Milliseconds 500 }
        $a = switch ($m) { "get_balance" { '"result":{"spendable":999999999999,"locked_or_unconfirmed":0}' } "get_addresses" { '"result":{"addresses":["bcnZfake"]}' } "get_status" { '"result":{"top_block_height":170}' }
            "create_transaction" { "`"result`":{`"binary_transaction`":`"00`",`"transaction`":{`"hash`":`"$('d' * 64)`",`"fee`":158000}}" } "send_transaction" { '"result":{"send_result":"broadcast"}' } default { '"error":{"code":-1,"message":"x"}' } }
        try { $o = [Text.Encoding]::UTF8.GetBytes("{`"id`":1,`"jsonrpc`":`"2.0`",$a}"); $c.Response.OutputStream.Write($o, 0, $o.Length); $c.Response.Close() } catch { } } }
function Fresh { if (Test-Path $d) { & icacls $d /reset /T /Q | Out-Null; Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"nostr_sk`":`"$("06" * 32)`",`"net`":`"test`",`"language`":`"uk`",`"relays`":[`"ws://127.0.0.1:9`"],`"node`":`"127.0.0.1:19558`",`"walletd`":`"http://127.0.0.1:19558`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}") }
function Put { Remove-Item "$d\trades\*" -Force -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText("$d\trades\$k.json", "{`"key`":`"$k`",`"offer_id`":`"$k`",`"role`":`"maker`",`"side`":`"seller`",`"state`":`"READY`",`"last_state`":`"READY`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"bcnZescrow`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("01" * 32)`",`"peer_pk`":`"79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798`",`"trade_id`":`"$("5" * 64)`",`"created`":1795600000}") }
function Get-Tr { try { Get-Content "$d\trades\$k.json" -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $null } }
function Start-Eng($a, $dir = $d) { $n = Get-Random; Start-Process $exe -ArgumentList "--data `"$dir`" --engine $a" -PassThru -WindowStyle Hidden -RedirectStandardOutput "$env:TEMP\bcnp2p-lock-o$n.txt" -RedirectStandardError "$env:TEMP\bcnp2p-lock-e$n.txt" }
function Sends { @(Get-Content $log -ErrorAction SilentlyContinue).Count }
Remove-Item "$env:TEMP\bcnp2p-lock-*.txt" -ErrorAction SilentlyContinue
if (Test-Path $log) { Remove-Item $log }
$job = Start-Job $serve -ArgumentList $log, 600; Start-Sleep 3
try {
    Write-Host "=== 1. two programs press 'deposit' on the same trade at the same moment, $Rounds times"
    Fresh; $bad = 0
    for ($i = 0; $i -lt $Rounds; $i++) {
        Put; if (Test-Path $log) { Remove-Item $log }
        # the second one names the folder differently (case, trailing slash): it is the same folder
        $p1 = Start-Eng "deposit $k"; $p2 = Start-Eng "deposit $k" ($d.ToUpper() + "\\")
        $p1.WaitForExit(); $p2.WaitForExit()
        if ((Sends) -ne 1 -or (Get-Tr).state -ne "LOCKED") { $bad++; Write-Host "     round $($i+1): $(Sends) send, state $((Get-Tr).state)" }
    }
    $errs = @(Get-ChildItem "$env:TEMP\bcnp2p-lock-e*.txt" | Where-Object { $_.Length -gt 0 }).Count; $both = @(Get-ChildItem "$env:TEMP\bcnp2p-lock-o*.txt" | Where-Object { (Get-Content $_.FullName -Raw) -match "deposited|error: trade is LOCKED" }).Count
    Check ($bad -eq 0 -and $errs -eq 0 -and $both -eq 2 * $Rounds) "coins sent exactly once in every round; both programs ran (the other one: trade is LOCKED), no crash"

    Write-Host "=== 2. a second window on the same folder"
    $p = Start-Process $exe -ArgumentList "--data `"$d`"" -PassThru; Start-Sleep 8
    $q = Start-Process $exe -ArgumentList "--data `"$($d.ToLower())\\`"" -PassThru; Start-Sleep 5
    $q.Refresh(); $msg = $null
    if ($q.MainWindowHandle -ne 0) { $w = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$q.MainWindowHandle); $msg = @($w.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join " | " }
    Check (-not $q.HasExited -and $msg -match "запущено|already") "the second one says the app is already open: '$msg'"
    if (-not $q.HasExited) { $q.Kill() }; [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(10000)) { $p.Kill() }

    Write-Host "=== 3. the trade file held by another program"
    Put; if (Test-Path $log) { Remove-Item $log }
    $fs = [IO.File]::Open("$d\trades\$k.json", "Open", "Read", "None")
    $e = Start-Eng "deposit $k"; Start-Sleep 2; $fs.Close(); $e.WaitForExit()
    Check ((Get-Tr).state -eq "LOCKED" -and (Sends) -eq 1) "held for 2 s: saved after a wait, deposit went once"
    Put; if (Test-Path $log) { Remove-Item $log }
    $fs = [IO.File]::Open("$d\trades\$k.json", "Open", "Read", "None")
    $e = Start-Eng "deposit $k"; $e.WaitForExit(); $fs.Close()
    Check ((Get-Tr).state -eq "READY" -and (Sends) -eq 0) "held all the time: nothing sent, the trade is still READY"

    Write-Host "=== 4. a folder that cannot be written"
    Put; if (Test-Path $log) { Remove-Item $log }
    & icacls "$d\trades" /deny "$($env:USERNAME):(W,D,DC,WD,AD)" /T /Q | Out-Null
    $o = "$env:TEMP\bcnp2p-lock-ro.txt"; Start-Process $exe -ArgumentList "--data `"$d`" --engine deposit $k" -Wait -NoNewWindow -RedirectStandardOutput $o
    $out = Get-Content $o -Raw; & icacls "$d\trades" /reset /T /Q | Out-Null
    Check ((Sends) -eq 0 -and (Get-Tr).state -eq "READY" -and $out -match "error") "read-only: nothing sent, said why: $($out.Trim())"
} finally { Get-CimInstance Win32_Process -Filter "Name='BCNP2P.exe'" | Where-Object { $_.CommandLine -match [regex]::Escape($d) } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }; Stop-Job $job -ErrorAction SilentlyContinue; Remove-Job $job -Force -ErrorAction SilentlyContinue }
& icacls $d /reset /T /Q | Out-Null; Remove-Item -Recurse -Force $d; Remove-Item "$env:TEMP\bcnp2p-lock-*.txt", $log -ErrorAction SilentlyContinue
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
