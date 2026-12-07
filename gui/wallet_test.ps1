# Wallet card, Wallet page and "available" hints in the real window; fake walletd and node on 127.0.0.1:19555. TEST ONLY.
param([string]$ShotDir)
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$AE = [Windows.Automation.AutomationElement]; $k = "ab" * 16; $d = "$env:TEMP\bcnp2p-wal"; $adr = "bcnZ" + ("A" * 94)
$serve = { param($top, $adr, $dep, $secs)
    $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:19555/"); $l.Start(); $end = (Get-Date).AddSeconds($secs)
    while ((Get-Date) -lt $end) { $ar = $l.BeginGetContext($null, $null); while (-not $ar.AsyncWaitHandle.WaitOne(300)) { if ((Get-Date) -ge $end) { $l.Close(); return } }
        $c = $l.EndGetContext($ar); $q = (New-Object IO.StreamReader $c.Request.InputStream).ReadToEnd()
        $a = if ($q -match 'get_balance') { '"result":{"spendable":199999842000,"locked_or_unconfirmed":300000000000}' } elseif ($q -match 'get_addresses') { "`"result`":{`"addresses`":[`"$adr`"]}" } elseif ($q -match 'get_status') { "`"result`":{`"top_block_height`":$top}" }
            elseif ($q -match 'get_unspents') { '"result":{"spendable":[],"locked_or_unconfirmed":[{"amount":300000000000,"height":168,"unlock_block_or_timestamp":0}]}' }
            elseif ($q -match 'get_transfers') { "`"result`":{`"blocks`":[{`"transactions`":[{`"hash`":`"$dep`",`"block_height`":160,`"block_hash`":`"aa`",`"timestamp`":1795606399,`"fee`":158000,`"transfers`":[{`"amount`":-300000000000,`"ours`":true},{`"amount`":100000000000,`"ours`":false},{`"amount`":199999842000,`"ours`":true}]},{`"hash`":`"$('e' * 64)`",`"block_height`":168,`"block_hash`":`"bb`",`"timestamp`":1795607000,`"fee`":1914192,`"transfers`":[{`"amount`":300000000000,`"ours`":true}]}]}]}" }
            else { '"error":{"code":-1,"message":"unexpected"}' }
        $o = [Text.Encoding]::UTF8.GetBytes("{`"id`":1,`"jsonrpc`":`"2.0`",$a}"); $c.Response.OutputStream.Write($o, 0, $o.Length); $c.Response.Close() } }
function All { @($script:root.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | Where-Object { -not $_.Current.IsOffscreen }) }
function Names { @(All | ForEach-Object { $_.Current.Name }) }
function Has($rx) { foreach ($q in 1..3) { if (@(Names) -match $rx) { return $true }; Start-Sleep 1 }; $false }   # the window redraws itself: read again
function Open($page, $open, $lang = "uk", $theme = "light") {
    if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"net`":`"test`",`"language`":`"$lang`",`"theme`":`"$theme`",`"relays`":[`"ws://127.0.0.1:9`"],`"node`":`"127.0.0.1:19555`",`"walletd`":`"http://127.0.0.1:19555`",`"market`":false}")
    $tr = { param($key, $state, $amt, $x) [IO.File]::WriteAllText("$d\trades\$key.json", "{`"key`":`"$key`",`"offer_id`":`"$key`",`"role`":`"maker`",`"side`":`"seller`",`"state`":`"$state`",`"amount`":`"$amt`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"x`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("01" * 32)`",`"peer_pk`":`"$("02" * 32)`",`"created`":1$x}") }
    & $tr $k "READY" "2500" ""; & $tr ("cd" * 16) "LOCKED" "1000" ",`"deposit_tx`":`"$('d' * 64)`""; & $tr ("ef" * 16) "CLAIMABLE" "700" ""; & $tr ("12" * 16) "RELEASED" "400" ",`"deposit_tx`":`"$('f' * 64)`""
    $env:BCNP2P_PAGE = $page; $env:BCNP2P_OPEN = $open; $script:p = Start-Process "$PSScriptRoot\dist\BCNP2P.exe" -ArgumentList "--data `"$d`"" -PassThru; Remove-Item Env:BCNP2P_PAGE, Env:BCNP2P_OPEN -ErrorAction SilentlyContinue
    Start-Sleep 16; $script:p.Refresh(); $script:root = $AE::FromHandle($script:p.MainWindowHandle)
}
function Shot($n) { if ($ShotDir) { $script:root.SetFocus(); Start-Sleep 1; $r = $script:root.Current.BoundingRectangle; $bmp = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); [Drawing.Graphics]::FromImage($bmp).CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $bmp.Save("$ShotDir\$n.png") } }
function Shut { if (-not $script:p.HasExited) { [void]$script:p.CloseMainWindow(); if (-not $script:p.WaitForExit(8000)) { $script:p.Kill() } } }
try {
    $job = Start-Job $serve -ArgumentList 170, $adr, ("d" * 64), 110; Start-Sleep 3
    Open "5" ""
    $t0 = Get-Date; while (-not (Has "^1 999\.99842$") -and ((Get-Date) - $t0).TotalSeconds -lt 30) { Start-Sleep 1 }; Write-Host "     shown after 16+$([int]((Get-Date) - $t0).TotalSeconds) s, window $([int]$script:root.Current.BoundingRectangle.Width)x$([int]$script:root.Current.BoundingRectangle.Height)"; if (-not (Has "^1 999\.99842$")) { Names | Select-Object -Unique | ForEach-Object { Write-Host "       $_" } }
    Check (Has "^1 999\.99842 BCN$") "available: 1 999.99842 BCN"
    Check ((Has "^3 000 BCN$") -and (Has "^Дозріє за 3 бл\. \(≈ 6 хв\)\.$")) "pending 3 000, ready in 3 blocks (height 168, top 170, depth 6)"
    Check ((Has "^1 000 BCN$") -and (Has "^угод: 1 · Можна забрати: 700 BCN$")) "escrow counts only LOCKED (READY, RELEASED do not)"
    Check (Has "Можна забрати: 700 BCN") "claimable 700"
    Check ((Has "^Доступно$") -and (Has "^1 999\.99842$") -and (Has "^В ескроу$")) "balance strip: available, in escrow (Wallet A: no total)"
    Check ((Names) -contains "Внесок в ескроу #cdcdcd") "history: deposit linked to its trade"
    Check ((Has "^−1 000\.00158$") -and (Has "^0\.00158$")) "history: deposit with its fee in the fee column"
    Check ((Has "^\+3 000$") -and -not (Has "0\.01914192")) "history: incoming, the sender's fee is not shown as ours"
    Check ((Has "^bcnZAAAA…AAAAAA$") -and (Has "^Копіювати$") -and (Has "^QR / отримати$")) "address shown short, with copy and QR"
    Check (-not ((Names) -ccontains "Надіслати BCN")) "no sending from a walletd that is not the app's test wallet"
    Shot "wallet"; Shut
    Open "1" $k
    $dep = $null; foreach ($q in 1..4) { if (-not $dep) { Start-Sleep 1; $dep = All | ? { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" -and $_.Current.Name -match "^Внести" } | Select-Object -First 1 } }
    Check ($dep -and -not $dep.Current.IsEnabled -and (Has "доступно 1 999.*підтверджується 3 000")) "2 500 BCN deposit: disabled with the reason"
    Shot "wallet-deposit"; Shut
    Open "2" ""
    $ed = All | ? { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Edit" }; function SetA($x) { $ed[0].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($x); Start-Sleep 1 }
    SetA "1000"; Check ((Has "Доступно: 1 999\.99842 BCN") -and -not (Has "ще підтверджується: внести") -and -not (Has "більше, ніж у вас")) "create 1000: available shown, no warning"
    SetA "2500"; Check (Has "ще підтверджується: внести їх можна буде пізніше") "create 2500: later"
    SetA "9000"; Check (Has "Це більше, ніж у вас є") "create 9000: more than you have"
    $all = All | ? { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" -and $_.Current.Name -eq "Усе" } | Select-Object -First 1; $all.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
    Check ($ed[0].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq "1999.89842") "All = available minus the fee reserve"
    Shot "wallet-create"; Shut
    [void](Wait-Job $job -Timeout 130); Remove-Job $job -Force
    $job = Start-Job $serve -ArgumentList 3668500, $adr, ("d" * 64), 25; Start-Sleep 3
    Open "5" ""; Check ((Has "не тієї мережі") -and -not (Has "1 999") -and -not (Has "^Ваша адреса$")) "main network walletd in test mode: warning, no balance, no address"; Shut
    [void](Wait-Job $job -Timeout 60); Remove-Job $job -Force
    Open "5" "" "en" "dark"; Start-Sleep 5; Check (Has "wallet does not answer") "no walletd: said so (English, dark)"; Shot "wallet-none"; Shut
} finally { Shut; Get-Job | Remove-Job -Force }
Remove-Item -Recurse -Force $d
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
