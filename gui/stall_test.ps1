# A walletd that stopped syncing (seen after a hung connection): the window must say so after 10 minutes.
# Fake walletd on 127.0.0.1:19559 stands at block 100, fake node on 19560 goes on from 104. TEST ONLY.
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$d = "$env:TEMP\bcnp2p-stall"; $exe = "$env:TEMP\bcnp2p-stall-exe\BCNP2P.exe"
New-Item -ItemType Directory -Force (Split-Path $exe) | Out-Null; Copy-Item "$PSScriptRoot\dist\BCNP2P.exe" $exe -Force
$serve = { param($secs)
    $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:19559/"); $l.Prefixes.Add("http://127.0.0.1:19560/"); $l.Start(); $t0 = Get-Date; $end = $t0.AddSeconds($secs)
    while ((Get-Date) -lt $end) { $ar = $l.BeginGetContext($null, $null); while (-not $ar.AsyncWaitHandle.WaitOne(200)) { if ((Get-Date) -ge $end) { $l.Close(); return } }
        $c = $l.EndGetContext($ar); $q = (New-Object IO.StreamReader $c.Request.InputStream).ReadToEnd(); $m = [regex]::Match($q, '"method":"(\w+)"').Groups[1].Value
        $node = $c.Request.Url.Port -eq 19560; $h = if ($node) { 104 + [int](((Get-Date) - $t0).TotalSeconds / 60) } else { 100 }
        $a = switch ($m) { "get_status" { "`"result`":{`"top_block_height`":$h,`"top_block_timestamp`":$([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())}" } "get_balance" { '"result":{"spendable":300000000000,"locked_or_unconfirmed":0}' } "get_addresses" { '"result":{"addresses":["bcnZfake"]}' } "get_transfers" { '"result":{"blocks":[]}' } default { '"error":{"code":-1,"message":"x"}' } }
        try { $o = [Text.Encoding]::UTF8.GetBytes("{`"id`":1,`"jsonrpc`":`"2.0`",$a}"); $c.Response.OutputStream.Write($o, 0, $o.Length); $c.Response.Close() } catch { } } }
if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
[IO.File]::WriteAllText("$d\settings.json", "{`"nostr_sk`":`"$("09" * 32)`",`"net`":`"test`",`"language`":`"uk`",`"relays`":[`"ws://127.0.0.1:9`"],`"node`":`"127.0.0.1:19560`",`"walletd`":`"http://127.0.0.1:19559`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}")
$job = Start-Job $serve -ArgumentList 900; Start-Sleep 3
$env:BCNP2P_PAGE = "5"; $p = Start-Process $exe -ArgumentList "--data `"$d`"" -PassThru; Remove-Item Env:BCNP2P_PAGE
try {
    Start-Sleep 60; $p.Refresh(); $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$p.MainWindowHandle)
    function Names { @($root.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) }
    Check (-not ((Names) -match "не оновлюється")) "after 1 min: no warning yet (a short pause is normal)"
    Start-Sleep 600
    $n = Names; Check ([bool]($n -match "Гаманець не оновлюється вже \d+ хв: він на блоці 100")) "after 11 min: '$(@($n -match 'не оновлюється')[0])'"
} finally { if (-not $p.HasExited) { [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(10000)) { $p.Kill() } }; Stop-Job $job; Remove-Job $job -Force }
Remove-Item -Recurse -Force $d
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
