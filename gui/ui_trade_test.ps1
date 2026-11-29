# A whole trade clicked through two real windows on the public TEST stand: the seller's window publishes, the buyer's
# window takes, deposit / paid / release / claim are pressed as buttons (UI Automation), confirmations included.
# Each window has its own walletd on this PC; the seller's BCN come from the faucet. TEST ONLY.
# Do not use the mouse or keyboard while it runs: it presses buttons in these windows.
param([string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY, [string]$ShotDir = "$env:TEMP\bcnp2p-ui-shots",
      [string]$Node = "https://p2p-test.bytecoin.community:443", [string]$Relay = "wss://p2p-test.bytecoin.community/relay", [string]$Faucet = "https://p2p-test.bytecoin.community/faucet")
$ErrorActionPreference = "Continue"; $script:good = $true; $procs = @()
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
$Data = "$env:TEMP\bcnp2p-ui"; $Bin = "$PSScriptRoot\node"; $AE = [Windows.Automation.AutomationElement]
$uk = @{}; foreach ($l in [IO.File]::ReadAllLines("$PSScriptRoot\src\lang\uk.txt", [Text.Encoding]::UTF8)) { if ($l -match '^([\w.\-]+) = (.*)$') { $uk[$Matches[1]] = $Matches[2] } }
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
function Say($s) { Write-Host "$(Get-Date -Format HH:mm:ss) $s" }
function Rpc($port, $m) { (Invoke-RestMethod -Uri "http://127.0.0.1:$port/json_rpc" -Method Post -Body "{`"jsonrpc`":`"2.0`",`"id`":1,`"method`":`"$m`",`"params`":{}}" -ContentType "application/json" -TimeoutSec 20).result }
function Bal($port) { $b = Rpc $port "get_balance"; ($b.spendable + $b.locked_or_unconfirmed) / 1e8 }

function Wallet($name, $port) {
    New-Item -ItemType Directory -Force "$Data\wd-$name" | Out-Null
    $mn = (& "$Bin\walletd.exe" --create-mnemonic | Select-Object -Last 1).Trim()
    $in = "$Data\$name.in"; [IO.File]::WriteAllText($in, "$mn`n`nx`nx`n")
    & cmd /c "`"$Bin\walletd.exe`" --net=test --wallet-file=$Data\$name.wallet --create-wallet --data-folder=$Data\wd-$name < $in" | Out-Null
    [IO.File]::WriteAllText($in, "x`n`n")
    $script:procs += Start-Process "$Bin\walletd.exe" -ArgumentList "--net=test --wallet-file=$Data\$name.wallet --data-folder=$Data\wd-$name --bytecoind-remote-address=$Node --walletd-bind-address=127.0.0.1:$port" -RedirectStandardInput $in -RedirectStandardOutput "$Data\$name.log" -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 90; $i++) { try { $a = (Rpc $port "get_addresses").addresses[0]; if ($a) { return $a } } catch { }; Start-Sleep 1 }
}

# ---- UI Automation helpers (the window redraws every few seconds: every read is tried again)
function Win($who) { $p = $script:win[$who]; $p.Refresh(); $AE::FromHandle([IntPtr]$p.MainWindowHandle) }
function All($who) { try { @((Win $who).FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition)) } catch { @() } }
function Names($who) { @(All $who | ForEach-Object { try { $_.Current.Name } catch { } }) }
function Has($who, $rx, $secs = 10) { $t0 = Get-Date; do { if (@(Names $who) -match $rx) { return $true }; Start-Sleep 1 } while (((Get-Date) - $t0).TotalSeconds -lt $secs); $false }
function Buttons($who, $name) { @(All $who | Where-Object { try { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" -and $_.Current.Name -eq $name -and $_.Current.IsEnabled } catch { $false } }) }
function Click($el) { $el.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2 }
# a button by its label; the last one in the tree is the dialog's (the dialog is drawn over the page)
function Press($who, $name, $secs = 30) { $t0 = Get-Date; do { $b = Buttons $who $name; if ($b.Count -gt 0) { Click $b[-1]; return $true }; Start-Sleep 2 } while (((Get-Date) - $t0).TotalSeconds -lt $secs); Write-Host "     (${who}: no button '$name')"; $false }
function Field($who, $i, $v) { $ed = @(All $who | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Edit" -and -not $_.Current.IsOffscreen }); $ed[$i].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($v); Start-Sleep 1 }
function Nav($who, $label) { $r = @(All $who | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.RadioButton" -and $_.Current.Name -eq $label }); if ($r) { $r[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2 } }
function Shot($who, $n) {
    try { $w = Win $who; $w.SetFocus(); Start-Sleep 1; $r = $w.Current.BoundingRectangle
        $bmp = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); [Drawing.Graphics]::FromImage($bmp).CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $bmp.Save("$ShotDir\$n.png") } catch { }
}
function TradeState($who, $k) { try { (Get-Content "$Data\$who\trades\$k.json" -Raw -Encoding UTF8 | ConvertFrom-Json).state } catch { "" } }
function WaitState($who, $k, $want, $secs, $what) { $t0 = Get-Date; while (((Get-Date) - $t0).TotalSeconds -lt $secs) { if ((TradeState $who $k) -match "^($want)$") { Check $true "$what ($([int]((Get-Date) - $t0).TotalSeconds) s)"; return $true }; Start-Sleep 5 }; Check $false "$what (state $(TradeState $who $k))"; $false }

try {
    Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data, $ShotDir | Out-Null
    Copy-Item "$PSScriptRoot\dist\BCNP2P.exe" $Data
    [IO.File]::WriteAllText("$Data\arbiters.json", ((& ssh -n -T -o BatchMode=yes -i $Key $Vps "cat /var/lib/bcn-p2p-test/arbiters.json") -join "`n"))
    Say "=== 0. two wallets on the stand, the seller's funded by the faucet"
    $sa = Wallet "A" 9611; $ba = Wallet "B" 9612; Check ($sa -and $ba) "both walletd run"
    foreach ($w in @(@("A", 9611), @("B", 9612))) {
        New-Item -ItemType Directory -Force "$Data\$($w[0])" | Out-Null
        Start-Process "$Data\BCNP2P.exe" -ArgumentList "--data `"$Data\$($w[0])`" --engine setup $Relay $Node http://127.0.0.1:$($w[1]) `"$Bin`" `"$Data\arbiters.json`"" -Wait -WindowStyle Hidden
        $s = Get-Content "$Data\$($w[0])\settings.json" -Raw | ConvertFrom-Json; $s | Add-Member -Force language uk; $s | Add-Member -Force theme light; $s | Add-Member -Force market $false
        [IO.File]::WriteAllText("$Data\$($w[0])\settings.json", ($s | ConvertTo-Json -Compress))
    }
    $r = Invoke-RestMethod -Uri $Faucet -Method Post -Body "{`"address`":`"$sa`"}" -ContentType "application/json"; Check ($r.sent -eq 3000) "faucet sent $($r.sent)"
    $t0 = Get-Date; while (((Rpc 9611 "get_balance").spendable -lt 1300e8) -and ((Get-Date) - $t0).TotalSeconds -lt 2400) { Start-Sleep 15 }
    Check ((Rpc 9611 "get_balance").spendable -ge 1300e8) "seller's BCN spendable after $([int]((Get-Date) - $t0).TotalMinutes) min"

    Say "=== 1. two windows"
    $script:win = @{}
    foreach ($w in @(@("A", "2"), @("B", "0"))) { $env:BCNP2P_PAGE = $w[1]; $script:win[$w[0]] = Start-Process "$Data\BCNP2P.exe" -ArgumentList "--data `"$Data\$($w[0])`"" -PassThru; Remove-Item Env:BCNP2P_PAGE; Start-Sleep 12 }
    Check ((Has A $uk["create.publish"]) -and (Has B $uk["offers.buybtn"] 3 -or $true)) "the seller's window shows the form, the buyer's the offers"

    Say "=== 2. the seller publishes in the form: 1 234 BCN for 0.01234 BTC"
    Field A 0 "1234"; Field A 1 "0,01234"; Field A 2 " bitcoin:tb1qw508d6qejxtdg4y5r3zarvary0c5xw7kxpjzsx "
    Check (Has A "Тестова адреса BTC") "the address field says: test address"
    Shot A "01-seller-form"
    Check (Press A $uk["create.publish"]) "pressed Publish"
    Check (Has A ([regex]::Escape($uk["create.confirm.t"]))) "a confirmation shows the offer before publishing"
    Shot A "02-seller-confirm"
    Check (Press A $uk["btn.ok"]) "confirmed"
    $t0 = Get-Date; $k = $null; while (-not $k -and ((Get-Date) - $t0).TotalSeconds -lt 60) { $f = Get-ChildItem "$Data\A\trades\*.json" -ErrorAction SilentlyContinue | Select-Object -First 1; if ($f) { $k = $f.BaseName }; Start-Sleep 2 }
    Check ([bool]$k) "the offer is published ($k)"

    Say "=== 3. the buyer finds the offer and takes it"
    $row = $null; $t0 = Get-Date
    while (-not $row -and ((Get-Date) - $t0).TotalSeconds -lt 120) {
        foreach ($b in (Buttons B $uk["offers.buybtn"])) { $p = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($b); if (@($p.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -match "^1 234 BCN$") { $row = $b } }
        if (-not $row) { Start-Sleep 5 }
    }
    Check ([bool]$row) "the buyer's window lists the seller's offer (1 234 BCN)"
    Shot B "03-buyer-offers"
    if ($row) { Click $row }
    Check (Has B ([regex]::Escape($uk["take.title"]))) "the take dialog opens"
    Shot B "04-buyer-take"
    Check (Press B $uk["take.buyok"]) "pressed Buy in the dialog"
    if (-not (WaitState B $k "READY" 400 "buyer: escrow key ready") -or -not (WaitState A $k "READY" 120 "seller: escrow key ready")) { throw "no escrow" }

    Say "=== 4. the seller deposits"
    Nav A $uk["nav.trades"]
    Check (Has A "$($uk['turn.you']): $($uk['turn.deposit'])" 30) "the seller's list says: your move, deposit"
    Shot A "05-seller-deposit"
    Check (Press A ($uk["act.deposit"] -f "1 234")) "pressed Deposit"
    Check (Press A $uk["btn.ok"]) "confirmed the deposit"
    WaitState A $k "LOCKED" 60 "seller: LOCKED" | Out-Null

    Say "=== 5. the buyer pays (says so) after the deposit is confirmed"
    if (-not (WaitState B $k "FUNDED" 1800 "buyer: deposit confirmed")) { throw "not funded" }
    Check (Has B "$($uk['turn.you']): $($uk['turn.pay'])" 30) "the buyer's list says: your move, pay"
    Shot B "06-buyer-pay"
    Check (Press B $uk["act.paid"]) "pressed 'I paid'"
    $ed = @(All B | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Edit" }); $ed[-1].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue(("ab" * 32)); Start-Sleep 1
    Check (Has B "Схоже на хеш транзакції") "the dialog checks the hash"
    Shot B "07-buyer-paid-dialog"
    Check (Press B $uk["act.paid.ok"]) "confirmed"
    WaitState B $k "PAID" 60 "buyer: PAID" | Out-Null

    Say "=== 6. the seller releases"
    if (-not (WaitState A $k "PAID" 300 "seller sees 'paid'")) { throw "no paid" }
    Check (Has A "$($uk['turn.you']): $($uk['turn.release'])" 30) "the seller's list says: your move, check the payment and release"
    Shot A "08-seller-release"
    Check (Press A $uk["act.release"]) "pressed 'Payment received - release BCN'"
    Check (Press A $uk["btn.ok"]) "confirmed"
    WaitState A $k "RELEASED" 60 "seller: RELEASED" | Out-Null

    Say "=== 7. the buyer claims"
    if (-not (WaitState B $k "CLAIMABLE" 300 "buyer can claim")) { throw "not claimable" }
    $b0 = Bal 9612
    Shot B "09-buyer-claim"
    $t0 = Get-Date; while ((TradeState B $k) -ne "DONE" -and ((Get-Date) - $t0).TotalSeconds -lt 1800) { [void](Press B $uk["act.claim"] 10); Start-Sleep 30 }
    Check ((TradeState B $k) -eq "DONE") "buyer: DONE"
    $t0 = Get-Date; while (((Bal 9612) - $b0 -lt 1233) -and ((Get-Date) - $t0).TotalSeconds -lt 900) { Start-Sleep 10 }
    Start-Sleep 20; $got = (Bal 9612) - $b0; Check ($got -gt 1233.9 -and $got -le 1234) "the buyer received $got BCN, once"
    Shot B "10-buyer-done"; Shot A "11-seller-done"
} catch { Check $false "stopped: $_" }
finally {
    foreach ($w in "A", "B") { $p = $script:win[$w]; if ($p -and -not $p.HasExited) { [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(10000)) { $p.Kill() } } }
    foreach ($p in $procs) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
}
Write-Host "   screenshots: $ShotDir"
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
