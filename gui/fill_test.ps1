# "Market price" button of the create form, in the real window through UI Automation. Publishes nothing. TEST ONLY.
param([string]$Shot)
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$AE = [Windows.Automation.AutomationElement]; $ValP = [Windows.Automation.ValuePattern]::Pattern; $inv = [Globalization.CultureInfo]::InvariantCulture
function L($k) { [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\src\lang\uk.txt"), "(?m)^$([regex]::Escape($k)) = (.+)$").Groups[1].Value.Trim() }
function All($type) { @($script:root.FindAll("Descendants", (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type))) | Where-Object { -not $_.Current.IsOffscreen }) }
function Edits { All ([Windows.Automation.ControlType]::Edit) }
function SetV($i, $v) { (Edits)[$i].GetCurrentPattern($ValP).SetValue($v); Start-Sleep -Milliseconds 400 }
function GetV($i) { (Edits)[$i].GetCurrentPattern($ValP).Current.Value }
function Texts { (All ([Windows.Automation.ControlType]::Text)) | ForEach-Object { $_.Current.Name } }
function Press { $b = (All ([Windows.Automation.ControlType]::Button)) | Where-Object { $_.Current.Name -eq (L "create.fill") } | Select-Object -First 1; $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 500 }
function Coin($n) { $r = (All ([Windows.Automation.ControlType]::RadioButton)) | Where-Object { $_.Current.Name -eq $n } | Select-Object -First 1; $r.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500 }
function Open($market) {
    $d = "$env:TEMP\bcnp2p-fill"; if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory $d | Out-Null
    [IO.File]::WriteAllText("$d\settings.json", "{`"net`":`"test`",`"language`":`"uk`",`"theme`":`"light`",`"relays`":[`"wss://p2p-test.bytecoin.community/relay`"],`"node`":`"https://p2p-test.bytecoin.community:443`",`"walletd`":`"http://127.0.0.1:9`",`"market`":$market}")
    $env:BCNP2P_PAGE = "2"; $script:p = Start-Process "$PSScriptRoot\dist\BCNP2P.exe" -ArgumentList "--data `"$d`"" -PassThru; Remove-Item Env:BCNP2P_PAGE
    Start-Sleep 5; $script:p.Refresh(); $script:root = $AE::FromHandle($script:p.MainWindowHandle)
}
function Near($v, $want) { $x = [double]::Parse($v, $inv); [math]::Abs($x / $want - 1) -lt 0.002 }
Open "true"
for ($i = 0; $i -lt 40 -and -not ((Texts) -match 'USDT\)'); $i++) { Start-Sleep 1 }
$line = (Texts) -match 'USDT\)' | Select-Object -First 1; Write-Host "   $line"
$usdt = [double]::Parse([regex]::Match($line, '\(([\d\.]+) USDT').Groups[1].Value, $inv)
SetV 0 "2500000"; Press; $btc = GetV 1
$line = (Texts) -match 'USDT\)' | Select-Object -First 1
$perBtc = [double]::Parse([regex]::Match($line, '([\d\.]+) BTC').Groups[1].Value, $inv)
Check ([math]::Abs([double]::Parse($btc, $inv) / ($perBtc * 2500000) - 1) -lt 0.01) "2 500 000 BCN -> $btc BTC (shown price $perBtc BTC per BCN)"
if ($Shot) { $script:p.Refresh(); $r = $script:root.Current.BoundingRectangle; $bmp = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height); $script:root.SetFocus(); Start-Sleep 1; [Drawing.Graphics]::FromImage($bmp).CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $bmp.Save($Shot) }
SetV 0 "5000000"; Check (Near (GetV 1) (2 * [double]::Parse($btc, $inv))) "the amount doubles -> the total follows: $(GetV 1)"
Coin "USDT-TRC20"; Check ([math]::Abs([double]::Parse((GetV 1), $inv) / ($usdt * 5000000) - 1) -lt 0.01) "another coin -> recalculated: $(GetV 1) USDT"
foreach ($cn in "XMR", "LTC", "ETH", "USDT-TON", "GRAM") { Coin $cn; $x = GetV 1; Check ($x -match '^\d+(\.\d{1,8})?$' -and [double]::Parse($x, $inv) -gt 0) "${cn}: $x" }
Coin "BTC"; SetV 1 "0.5"; SetV 0 "100"; Check ((GetV 1) -eq "0.5") "a total typed by hand is kept"
SetV 0 "1"; Press; Check ((GetV 1) -eq "" -and (Texts) -contains (L "create.fill.small")) "1 BCN is below 1 satoshi: nothing filled, explained"
SetV 0 ""; Press; Check ((GetV 1) -eq "" -and (Texts) -contains (L "create.fill.amount")) "no amount: nothing filled, explained"
SetV 0 "1000,5"; SetV 1 "0,01"; Check ([bool]((Texts) -match "1 000.5 BCN")) "1000,5 is understood as 1000.5 and shown: $((Texts) -match '1 000.5 BCN')"
function Publish { $b = (All ([Windows.Automation.ControlType]::Button)) | Where-Object { $_.Current.Name -eq (L "create.publish") } | Select-Object -First 1; $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
function Offers0 { @(Get-ChildItem "$env:TEMP\bcnp2p-fill\trades" -ErrorAction SilentlyContinue).Count }
SetV 2 "tb1qtestaddress"
SetV 0 "1,000"; Check ((Texts) -contains (L "create.ambiguous")) "1,000 is ambiguous: explained"; Publish; Check ((Offers0) -eq 0) "and not published"
SetV 0 "1000"; SetV 1 "0.00000076"; Check ([bool]((Texts) -match "0.00000546 BTC")) "76 satoshi: too small, explained"; Publish; Check ((Offers0) -eq 0) "and not published"
SetV 1 "0.00002"; Check ((Texts) -contains (L "create.smallsum")) "2000 satoshi: fee warning"
SetV 1 "0.01"; Check (-not ((Texts) -contains (L "create.smallsum"))) "0.01 BTC: no warning"
[void]$script:p.CloseMainWindow(); [void]$script:p.WaitForExit(10000)
Open "false"; SetV 0 "1000"; Press; Check ((GetV 1) -eq "" -and (Texts) -contains (L "create.fill.off")) "rate off: nothing filled, explained"
[void]$script:p.CloseMainWindow(); [void]$script:p.WaitForExit(10000)
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
