# Unpacks the portable zip, starts the real window, presses "Get test BCN", closes, moves the folder, starts again. TEST ONLY.
$ErrorActionPreference = "Stop"; $script:good = $true
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.IO.Compression.FileSystem
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
function Rpc($m) { (Invoke-RestMethod -Uri "http://127.0.0.1:18070/json_rpc" -Method Post -Body "{`"jsonrpc`":`"2.0`",`"id`":1,`"method`":`"$m`",`"params`":{}}" -ContentType "application/json" -TimeoutSec 10).result }
function Addr { for ($i = 0; $i -lt 60; $i++) { try { $a = (Rpc "get_addresses").addresses[0]; if ($a) { return $a } } catch { }; Start-Sleep 1 } }
function Ours($dir) { @(Get-Process walletd -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dir\*" }) }
function Open($dir) { $env:BCNP2P_PAGE = "4"; $p = Start-Process "$dir\BCNP2P.exe" -PassThru; Remove-Item Env:BCNP2P_PAGE; $p }
function Close-App($p, $dir) { $p.Refresh(); [void]$p.CloseMainWindow(); [void]$p.WaitForExit(15000); Start-Sleep 2; $left = Ours $dir; Check ($p.HasExited -and $left.Count -eq 0) "closing the app stops its walletd"; foreach ($w in $left) { Stop-Process -Id $w.Id -Force } ; if (-not $p.HasExited) { $p.Kill() } }
if (Get-NetTCPConnection -LocalPort 18070 -State Listen -ErrorAction SilentlyContinue) { throw "port 18070 is in use" }
$zip = (Get-ChildItem "$PSScriptRoot\release\*-win-portable.zip")[0]
$sum = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash.ToLower(); Check ((Get-Content "$PSScriptRoot\release\SHA256SUMS.txt") -match $sum) "SHA256SUMS matches"
$b = "$env:TEMP\bcnp2p port able"; if (Test-Path $b) { Remove-Item -Recurse -Force $b }   # a path with spaces on purpose
[IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, $b); $dir = (Get-ChildItem $b -Directory)[0].FullName
$p = Open $dir; $a = Addr
Check ([bool]$a) "the app started its test wallet"
Check ((Ours $dir).Count -eq 1) "walletd.exe runs from the unpacked folder"
Check ((Test-Path "$dir\data\settings.json") -and (Test-Path "$dir\data\testwallet\test.wallet")) "everything is kept in the folder's data"
$root = $null; for ($i = 0; $i -lt 20 -and -not $root; $i++) { $p.Refresh(); if ($p.MainWindowHandle -ne 0) { $root = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle) }; Start-Sleep 1 }
$txt = @("uk", "en") | ForEach-Object { [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\src\lang\$_.txt"), '(?m)^tw\.faucet = (.+)$').Groups[1].Value.Trim() }
$btn = $null; for ($i = 0; $i -lt 20 -and -not $btn; $i++) { foreach ($x in $txt) { if (-not $btn) { $btn = $root.FindFirst("Descendants", (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $x))) } }; Start-Sleep 1 }
Check ([bool]$btn) "Settings shows the faucet button"
for ($i = 0; $i -lt 60; $i++) { if ([math]::Abs((Rpc "get_status").top_block_height - (Invoke-RestMethod -Uri https://p2p-test.bytecoin.community/json_rpc -Method Post -Body '{"jsonrpc":"2.0","id":1,"method":"get_status","params":{}}').result.top_block_height) -lt 2) { break }; Start-Sleep 2 }
if ($btn) { $w = [Windows.Automation.TreeWalker]::ControlViewWalker; while ($btn -and $btn.Current.ControlType -ne [Windows.Automation.ControlType]::Button) { $btn = $w.GetParent($btn) }; $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
$bal = 0; for ($i = 0; $i -lt 60 -and $bal -le 0; $i++) { $x = Rpc "get_balance"; $bal = ($x.spendable + $x.locked_or_unconfirmed) / 1e8; Start-Sleep 5 }
Check ($bal -eq 3000) "the faucet button brought $bal test BCN"
Close-App $p $dir
$dir2 = "$b\moved"; Move-Item $dir $dir2
$p = Open $dir2; $a2 = Addr
Check ($a2 -eq $a -and (Ours $dir2).Count -eq 1) "after moving the folder the same wallet opens"
Close-App $p $dir2
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
