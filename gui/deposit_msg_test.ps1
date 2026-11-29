# Deposit with unconfirmed or too few coins: the window explains it. Fake walletd and node on 127.0.0.1:19555, no real wallet. TEST ONLY.
param([string]$Shot)
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$AE = [Windows.Automation.AutomationElement]; $k = "ab" * 16; $d = "$env:TEMP\bcnp2p-depmsg"
foreach ($case in @(@{ s = 0; p = 300000000000; want = "0 BCN.*3 000 BCN"; what = "coins being confirmed" }, @{ s = 50000000000; p = 0; want = "500"; what = "too few coins" })) {
    if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", '{"net":"test","language":"uk","theme":"dark","relays":["ws://127.0.0.1:9"],"node":"127.0.0.1:19555","walletd":"http://127.0.0.1:19555","market":false}')
    [IO.File]::WriteAllText("$d\trades\$k.json", "{`"key`":`"$k`",`"offer_id`":`"$k`",`"role`":`"maker`",`"side`":`"seller`",`"state`":`"READY`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"x`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("01" * 32)`",`"peer_pk`":`"$("02" * 32)`",`"created`":1}")
    $job = Start-Job -ArgumentList $case.s, $case.p { param($s, $pend)
        $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:19555/"); $l.Start()
        $end = (Get-Date).AddSeconds(40); while ((Get-Date) -lt $end) { $ar = $l.BeginGetContext($null, $null); while (-not $ar.AsyncWaitHandle.WaitOne(500)) { if ((Get-Date) -ge $end) { $l.Close(); return } }; $c = $l.EndGetContext($ar); $q = (New-Object IO.StreamReader $c.Request.InputStream).ReadToEnd()
            $a = if ($q -match 'get_balance') { "`"result`":{`"spendable`":$s,`"locked_or_unconfirmed`":$pend}" } elseif ($q -match 'get_addresses') { '"result":{"addresses":["bcnZfake"]}' } elseif ($q -match 'get_status') { '"result":{"top_block_height":170}' } else { '"error":{"code":-301,"data":{},"message":"Not enough spendable funds, together with fee at least 1''000 is required to send transaction"}' }
            $o = [Text.Encoding]::UTF8.GetBytes("{`"id`":1,`"jsonrpc`":`"2.0`",$a}"); $c.Response.OutputStream.Write($o, 0, $o.Length); $c.Response.Close() } }
    Start-Sleep 3
    $env:BCNP2P_OPEN = $k; $p = Start-Process "$PSScriptRoot\dist\BCNP2P.exe" -ArgumentList "--data `"$d`"" -PassThru; Remove-Item Env:BCNP2P_OPEN
    try {
        Start-Sleep 14; $p.Refresh(); $root = $AE::FromHandle($p.MainWindowHandle)
        function All { @($root.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | Where-Object { -not $_.Current.IsOffscreen }) }
        function Press($rx) { $x = All | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" -and $_.Current.Name -match $rx } | Select-Object -Last 1; if (-not $x) { throw "no button $rx" }; $x.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2 }
        if ($case.p) { Check ([bool]((All | % { $_.Current.Name }) -match "Підтверджується: 3 000 BCN")) "the side panel shows the pending coins separately" }
        $dep = $null; foreach ($q in 1..4) { if (-not $dep) { Start-Sleep 1; $dep = All | ? { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" -and $_.Current.Name -match "^Внести" } | Select-Object -First 1 } }
        Write-Host "     dep=$([bool]$dep) enabled=$($dep.Current.IsEnabled)"
        Check ($dep -and -not $dep.Current.IsEnabled) "the deposit button is disabled"
        $t = @(All | % { $_.Current.Name } | ? { $_ -match "доступно [0-9]" }); Check ($t.Count -gt 0 -and "$($t[0])" -match $case.want) "$($case.what): $($t | Select-Object -First 1)"
        Check (-not ((All | % { $_.Current.Name }) -match "create_transaction")) "no raw error"
        Check ((Get-Content "$d\trades\$k.json" -Raw) -match '"READY"') "the trade stays READY"
        if ($Shot -and $case.p) { $r = $root.Current.BoundingRectangle; $bmp = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); [Drawing.Graphics]::FromImage($bmp).CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $bmp.Save($Shot) }
    } finally { if (-not $p.HasExited) { [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(8000)) { $p.Kill() } }; [void](Wait-Job $job -Timeout 60); Remove-Job $job -Force }
}
Remove-Item -Recurse -Force $d
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
