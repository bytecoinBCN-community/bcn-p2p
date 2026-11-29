# Payment addresses, deposit with a dead relay, dates and the trade history window. Fake walletd on 127.0.0.1:19555. TEST ONLY.
param([string]$ShotDir)
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$PSScriptRoot\dist\BCNP2P.exe")); $PA = $asm.GetType("BcnP2P.PayAddress")
function Addr($a, $coin) { $r = $PA.GetMethod("Test").Invoke($null, @($a, $coin)); if ("$($r.R)" -eq "Other") { "Other:$($r.Other)" } else { "$($r.R)" } }
Write-Host "=== 1. addresses"
$xmr = "888tNkZrPN6JsEgekjMnABU4TBzc2Dt29EPAvkRxbANsAnjyPbb3iQ1YBRk1UXcdRsiKc9dhwMVgN5S9cQUiyoogDavup3H"
foreach ($x in @("BTC", "1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa", "Ok"), @("BTC", "3J98t1WpEZ73CNmQviecrnyiWrnqRhWNLy", "Ok"), @("BTC", "bc1qw508d6qejxtdg4y5r3zarvary0c5xw7kv8f3t4", "Ok"), @("BTC", "BC1QW508D6QEJXTDG4Y5R3ZARVARY0C5XW7KV8F3T4", "Ok"),
    @("BTC", "bc1p0xlxvlhemja6c4dqv22uapctqupfhlxm9h8z3k2e72q4k9hcz7vqzk5jj0", "Ok"), @("BTC", "tb1qw508d6qejxtdg4y5r3zarvary0c5xw7kxpjzsx", "Testnet"), @("BTC", "bc1qw508d6qejxtdg4y5r3zarvary0c5xw7kv8f3t5", "Bad"), @("BTC", "bc1qw508d6qejxtdg4y5r3zarvary0c5xw7kV8f3t4", "Bad"),
    @("BTC", "1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNb", "Bad"), @("LTC", "ltc1qw508d6qejxtdg4y5r3zarvary0c5xw7kgmn4n9", "Ok"), @("LTC", "bc1qw508d6qejxtdg4y5r3zarvary0c5xw7kv8f3t4", "Other:BTC"), @("XMR", $xmr, "Ok"), @("XMR", ($xmr.Substring(0, 94) + "J"), "Bad"), @("BTC", $xmr, "Other:XMR"),
    @("ETH", "0x5aAeb6053F3E94C9b9A09f33669435E7Ef1BeAed", "Ok"), @("ETH", "0x5aAeb6053F3E94C9b9A09f33669435E7Ef1BeAeD", "Bad"), @("ETH", "0x5aaeb6053f3e94c9b9a09f33669435e7ef1beaed", "Ok"), @("ETH", "0x5aaeb6053f3e94c9b9a09f33669435e7ef1beae", "Bad"),
    @("USDT-TRC20", "TR7NHqjeKQxGTCi8q8ZY4pL8otSzgjLj6t", "Ok"), @("USDT-TRC20", "TR7NHqjeKQxGTCi8q8ZY4pL8otSzgjLj6u", "Bad"), @("USDT-TRC20", "0x5aAeb6053F3E94C9b9A09f33669435E7Ef1BeAed", "Other:ETH"),
    @("GRAM", "EQCxE6mUtQJKFnGfaROTKOt1lZbDiiX1kCixRv7Nw2Id_sDs", "Ok"), @("USDT-TON", "EQCxE6mUtQJKFnGfaROTKOt1lZbDiiX1kCixRv7Nw2Id_sDs", "Ok"), @("GRAM", "EQCxE6mUtQJKFnGfaROTKOt1lZbDiiX1kCixRv7Nw2Id_sDt", "Bad"), @("GRAM", "TR7NHqjeKQxGTCi8q8ZY4pL8otSzgjLj6t", "Other:TRON"),
    @("BTC", "bcnZ7YS1fQd4ExsoWwMoQfe9sRz8HDakS8ivkE9AiPPj1VB1e93gcAPUkoSyTvTSg3jExsXjfAHdA3QyCNHquSde2AsGEUXK2t", "Other:BCN"), @("BTC", "1$([char]0x0410)1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa", "Letters"), @("BTC", ("1" * 200), "TooLong"), @("BTC", "", "Empty"), @("BTC", "tb1qx", "Bad")) { $r = Addr $x[1] $x[0]; Check ($r -eq $x[2]) "$($x[0]) $($x[1].Substring(0, [math]::Min(14, $x[1].Length))) -> $r" }
foreach ($x in @(" bc1q w508`r`n`t$([char]0xA0)$([char]0x200B)$([char]0xFEFF)x ", "bc1qw508x"), @("bitcoin:1A1z?amount=1&label=a", "1A1z"), @("ethereum:0xabc", "0xabc"), @("`"TR7N`"", "TR7N"), @("ton://transfer/EQCx?amount=1", "EQCx"), @("", "")) { $r = $PA.GetMethod("Clean").Invoke($null, @($x[0])); Check ($r -ceq $x[1]) "cleaned: '$r'" }
Check (-not $PA.GetMethod("Safe").Invoke($null, @("a b")) -and -not $PA.GetMethod("Safe").Invoke($null, @("x" * 129)) -and $PA.GetMethod("Safe").Invoke($null, @("bc1qx"))) "a counterparty's address: short printable ASCII only"

Write-Host "=== 2. deposit with a dead relay: coins go once"
$d = "$env:TEMP\bcnp2p-hist"; $k = "ab" * 16; $log = "$env:TEMP\bcnp2p-hist-rpc.txt"
$serve = { param($log, $secs, $mode)
    $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:19555/"); $l.Start(); $end = (Get-Date).AddSeconds($secs)
    while ((Get-Date) -lt $end) { $ar = $l.BeginGetContext($null, $null); while (-not $ar.AsyncWaitHandle.WaitOne(200)) { if ((Get-Date) -ge $end) { $l.Close(); return } }
        $c = $l.EndGetContext($ar); $q = (New-Object IO.StreamReader $c.Request.InputStream).ReadToEnd(); $m = [regex]::Match($q, '"method":"(\w+)"').Groups[1].Value; [IO.File]::AppendAllText($log, "$m`n")
        $a = switch ($m) { "get_balance" { '"result":{"spendable":999999999999,"locked_or_unconfirmed":0}' } "get_addresses" { '"result":{"addresses":["bcnZfake"]}' } "get_status" { '"result":{"top_block_height":170}' } "create_transaction" { "`"result`":{`"binary_transaction`":`"00`",`"transaction`":{`"hash`":`"$('d' * 64)`",`"fee`":158000}}" }
            "send_transaction" { if ($mode -eq "refuse") { '"error":{"code":-1,"message":"refused"}' } else { '"result":{"send_result":"broadcast"}' } } default { '"error":{"code":-1,"message":"x"}' } }
        $o = [Text.Encoding]::UTF8.GetBytes("{`"id`":1,`"jsonrpc`":`"2.0`",$a}"); $c.Response.OutputStream.Write($o, 0, $o.Length); $c.Response.Close() } }
function Fresh($relay = "ws://127.0.0.1:9") { if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"net`":`"test`",`"language`":`"uk`",`"theme`":`"light`",`"relays`":[`"$relay`"],`"node`":`"127.0.0.1:19555`",`"walletd`":`"http://127.0.0.1:19555`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}") }
function Put($key, $state, $side, $x = "") { [IO.File]::WriteAllText("$d\trades\$key.json", "{`"key`":`"$key`",`"offer_id`":`"$key`",`"role`":`"maker`",`"side`":`"$side`",`"state`":`"$state`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"bcnZescrow`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$("01" * 32)`",`"peer_pk`":`"79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798`",`"trade_id`":`"$("5" * 64)`",`"created`":1795600000$x}") }
function Get-Tr($key) { Get-Content "$d\trades\$key.json" -Raw -Encoding UTF8 | ConvertFrom-Json }
function Eng($a) { Start-Process "$PSScriptRoot\dist\BCNP2P.exe" -ArgumentList "--data `"$d`" --engine $a" -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt"; [string](Get-Content "$d\o.txt" -Raw) }
function Sends { @(Get-Content $log -ErrorAction SilentlyContinue | Where-Object { $_ -eq "send_transaction" }).Count }
if (Test-Path $log) { Remove-Item $log }
$job = Start-Job $serve -ArgumentList $log, 45, "ok"; Start-Sleep 3
Fresh; Put $k "READY" "seller" ",`"last_state`":`"READY`""; $o = Eng "deposit $k"; $t = Get-Tr $k
Check ($t.state -eq "LOCKED" -and (Sends) -eq 1 -and @($t.outbox).Count -eq 1) "relay dead: LOCKED, sent once, message waits ($((Sends)) send)"
Check ($t.deposit_fee -eq 158000 -and $t.times.LOCKED -gt 1790000000) "fee and date of the deposit kept"
$o = Eng "deposit $k"; Check ((Sends) -eq 1 -and $o -match "error") "a second deposit is refused: $($o.Trim())"
[void](Wait-Job $job -Timeout 60); Remove-Job $job -Force; Remove-Item $log
$job = Start-Job $serve -ArgumentList $log, 20, "refuse"; Start-Sleep 3
Put $k "READY" "seller" ",`"last_state`":`"READY`""; $o = Eng "deposit $k"; $t = Get-Tr $k
Check ($t.state -eq "READY" -and -not $t.deposit_tx -and -not $t.times.LOCKED) "walletd refuses: back to READY, nothing recorded as deposited"
[void](Wait-Job $job -Timeout 40); Remove-Job $job -Force

Write-Host "=== 3. the waiting message goes out when a relay answers (the stand relay)"
Fresh "wss://p2p-test.bytecoin.community/relay"; Put $k "LOCKED" "seller" ",`"last_state`":`"LOCKED`",`"outbox`":[{`"to`":`"79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798`",`"msg`":`"{\`"t\`":\`"locked\`"}`"}]"
Eng "sync" | Out-Null; $t = Get-Tr $k; Check (-not $t.outbox -and "$($t.log)" -match "delivered") "delivered, queue empty"


Write-Host "=== 4. the window"
$AE = [Windows.Automation.AutomationElement]
function All { @($script:root.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | Where-Object { -not $_.Current.IsOffscreen }) }
function Names { @(All | ForEach-Object { $_.Current.Name }) }
function Has($rx) { foreach ($q in 1..3) { if (@(Names) -match $rx) { return $true }; Start-Sleep 1 }; $false }   # the window redraws itself: read again
function Press($n, $type) { $x = All | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.$type" -and $_.Current.Name -match $n } | Select-Object -First 1; if (-not $x) { throw "no $type $n" }; if ($type -eq "RadioButton") { $x.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() } else { $x.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }; Start-Sleep 1 }
function Open($page, $open) { $env:BCNP2P_PAGE = $page; $env:BCNP2P_OPEN = $open; $script:p = Start-Process "$PSScriptRoot\dist\BCNP2P.exe" -ArgumentList "--data `"$d`"" -PassThru; Remove-Item Env:BCNP2P_PAGE, Env:BCNP2P_OPEN -ErrorAction SilentlyContinue; Start-Sleep 14; $script:p.Refresh(); $script:root = $AE::FromHandle($script:p.MainWindowHandle) }
function Shut { if ($script:p -and -not $script:p.HasExited) { [void]$script:p.CloseMainWindow(); if (-not $script:p.WaitForExit(8000)) { $script:p.Kill() } } }
function Shot($n) { if ($ShotDir) { $script:root.SetFocus(); Start-Sleep 1; $r = $script:root.Current.BoundingRectangle; $bmp = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); [Drawing.Graphics]::FromImage($bmp).CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $bmp.Save("$ShotDir\$n.png") } }
try {
    Fresh; $new = "cd" * 16; $old = "ef" * 16
    Put $k "LOCKED" "seller"
    Put $new "DONE" "buyer" ",`"last_state`":`"DONE`",`"times`":{`"TAKEN`":1795605954,`"READY`":1795606012,`"LOCKED`":1795606293,`"FUNDED`":1795606500,`"PAID`":1795606600,`"CLAIMABLE`":1795606700,`"DONE`":1795607219},`"rate`":{`"at`":1795605900,`"bcn_usdt`":`"0.0000445`",`"indicative`":true},`"deposit_tx`":`"$('d' * 64)`",`"xtxid`":`"test-1`",`"xaddr`":`"tb1qw508d6qejxtdg4y5r3zarvary0c5xw7kxpjzsx`",`"claim_tx`":`"$('e' * 64)`",`"claim_to`":`"bcnZmine`",`"claim_amount`":100000000000,`"claim_fee`":158000,`"arb`":{`"name`":`"test-arb2`"}"
    Put $old "CLOSED" "seller"
    Open "1" $k
    Check ((Has "Продаж 1 000 BCN") -and -not (Has "^Завершено [0-9]")) "default filter: active trades only in the list"
    Press "^Завершені$" "RadioButton"
    Check (Has "^Завершено 25\.11\.2026") "finished trade shows its end date"
    Check (Has "^Створено 2[0-9]\.11\.2026") "a trade from an older version: creation date only, no invented end"
    $row = All | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" -and $_.Current.BoundingRectangle.Height -gt 40 -and $_.FindFirst("Descendants", (New-Object Windows.Automation.PropertyCondition($AE::NameProperty, "Купівля 1 000 BCN за 0.01 BTC"))) } | Select-Object -First 1; if ($row) { $row.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
    $x = $null; for ($q = 0; $q -lt 8 -and -not $x; $q++) { $x = All | Where-Object { $_.Current.Name -match "Купівля 1 000" } | Select-Object -First 1; if (-not $x) { Start-Sleep 1 } }; Check ([bool]$x) "the finished list has the new trade"
    $y = All | Where-Object { $_.Current.Name -match "Подробиці угоди" } | Select-Object -First 1; Check ([bool]$y) "details link is there"
    if ($y) { $rc = $y.Current.BoundingRectangle; $pt = New-Object Windows.Point ($rc.X + 20), ($rc.Y + $rc.Height / 2); Add-Type -Name Mouse -Namespace W -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern void mouse_event(int f,int x,int y,int d,int e);' ; $script:root.SetFocus(); Start-Sleep 1; [void][W.Mouse]::SetCursorPos([int]$pt.X, [int]$pt.Y); [W.Mouse]::mouse_event(2, 0, 0, 0, 0); [W.Mouse]::mouse_event(4, 0, 0, 0, 0); Start-Sleep 2 }
    $n = @($script:root.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name })
    Check ([bool]($n -match "0\.0000445 USDT за 1 BCN.*орієнтовно")) "rate of that moment"
    Check ([bool]($n -match "999\.99842 BCN \(комісія 0\.00158\)")) "received and fee"
    Check (($n -contains "bcnZmine") -and ($n -contains "test-arb2") -and ($n -contains ("e" * 64))) "address, arbitrator, transactions"
    Check ($n -contains "Ваша нотатка") "private note"
    Shot "hist"; Shut
    Open "2" ""
    $ed = All | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Edit" }; $vp = [Windows.Automation.ValuePattern]::Pattern
    function SetX($v) { $ed[2].GetCurrentPattern($vp).SetValue($v); Start-Sleep 1 }
    Check (Has "Починається з bc1, 1 або 3") "empty field: hint for the coin"
    SetX " bitcoin:1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa?amount=1 "; Check ((Has "Адреса BTC без помилок: 1A1zP1eP…v7DivfNa") -and (Has "схоже на справжню")) "real address on testnet: correct, and a warning"
    SetX "tb1qw508d6qejxtdg4y5r3zarvary0c5xw7kxpjzsx"; Check (Has "Тестова адреса BTC") "test address"
    SetX "0x5aAeb6053F3E94C9b9A09f33669435E7Ef1BeAed"; Check (Has "Схоже на адресу ETH, а потрібна BTC") "another coin's address"
    SetX "vyhadana-adresa"; Check ((Has "Це не адреса BTC") -and (Has "можна вказати й вигадану")) "invented address on testnet: allowed, said so"
    Shot "hist-addr"; Shut
} finally { Shut; Get-Job | Remove-Job -Force }
Remove-Item -Recurse -Force $d; Remove-Item $log -ErrorAction SilentlyContinue
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
