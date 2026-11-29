# Amounts: typed text, canonical numbers, hostile offers (both engines, relay on 166). TEST ONLY.
param([string]$Srv = $env:BCNP2P_TEST_SRV)
$ErrorActionPreference = "Stop"; $script:good = $true
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$PSScriptRoot\dist\BCNP2P.exe")); $T = $asm.GetType("BcnP2P.Amounts"); $Eng = $asm.GetType("BcnP2P.Engine")
function Typed($s, $coin) { $a = [object[]]@($s, $coin, $false); $r = $T.GetMethod("Typed").Invoke($null, $a); if ($a[2]) { "ambiguous" } elseif ($r -eq $null) { "bad" } else { $T.GetMethod("Text").Invoke($null, @([decimal]$r)) } }
Write-Host "=== 1. typed text"
foreach ($x in @("1000", "1000"), @("1000,5", "1000.5"), @("1000.5", "1000.5"), @("2 500 000", "2500000"), @("2$([char]0xA0)500$([char]0x202F)000,25", "2500000.25"), @("0,001", "0.001"), @("1,000", "ambiguous"), @("12,345", "ambiguous"),
    @("1.000,5", "ambiguous"), @("1,000.5", "ambiguous"), @("1.000.000", "ambiguous"), @("1,5,5", "ambiguous"), @("-5", "bad"), @("5-", "bad"), @("1e3", "bad"), @("0", "bad"), @("", "bad"), @("abc", "bad"), @(".5", "bad"), @("5.", "bad"), @("0x10", "bad"),
    @("0.123456789", "bad"), @("184467440738", "bad"), @("99999999999999", "bad"), @([string][char]0x0661, "bad")) { $r = Typed $x[0] "BCN"; Check ($r -eq $x[1]) "BCN '$($x[0])' -> $r" }
foreach ($x in @("0,00000546", "BTC", "0.00000546"), @("0.000000001", "BTC", "bad"), @("0.000000001", "XMR", "0.000000001"), @("1.1234567", "USDT-TRC20", "bad")) { $r = Typed $x[0] $x[1]; Check ($r -eq $x[2]) "$($x[1]) '$($x[0])' -> $r" }
Write-Host "=== 2. engine"
foreach ($x in @("1000.5", 100050000000), @("1000,5", $null), @("1,000", $null), @(" 5", $null), @("5`n", $null)) { try { $r = $Eng.GetMethod("ToAtomic").Invoke($null, @($x[0])) } catch { $r = $null }; Check ($r -eq $x[1]) "ToAtomic '$($x[0].Trim())' -> $(if ($r -eq $null) { 'refused' } else { $r })" }
foreach ($x in @("BTC", "0.00000545", $true), @("BTC", "0.00000546", $false), @("LTC", "0.0000545", $true), @("LTC", "0.0000546", $false), @("XMR", "0.000001", $false)) { Check ($T.GetMethod("Dust").Invoke($null, @($x[0], [decimal]::Parse($x[1], [Globalization.CultureInfo]::InvariantCulture))) -eq $x[2]) "$($x[1]) $($x[0]) too small: $($x[2])" }
Write-Host "=== 3. offers of others, relay on 166"
$R0 = "/srv/hdd/tests/p2p-escrow"; $W = "$R0/amttest"; $d = "$env:TEMP\bcnp2p-amt"; if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory $d | Out-Null
$py = @'
import sys, os, time, hashlib
sys.path.insert(0, "/srv/hdd/tests/p2p-escrow/cli")
import nostr, bcnp2p
for name, amt, fa in (("good", "1000.5", "0.01"), ("comma", "1000,5", "0.01"), ("group", "1,000", "0.01"), ("exp", "1e3", "0.01"), ("under", "1_000", "0.01"), ("neg", "-5", "0.01"), ("total", "1000", "0,01"), ("dust", "1000", "0.00000043")):
    oid = hashlib.sha256(name.encode()).hexdigest()[:32]
    tags = [["d", oid], ["k", "buy"], ["f", "BTC"], ["s", "pending"], ["amt", amt], ["fa", fa], ["pm", "BTC"], ["network", "test"], ["layer", "onchain"], ["y", bcnp2p.APP], ["z", "order"],
            ["proto", "escrow"], ["pv", "2"], ["mc", "00" * 32], ["expiration", str(int(time.time()) + 3600)]]
    nostr.publish(["ws://127.0.0.1:7447"], nostr.make_event(nostr.new_secret(), bcnp2p.K_OFFER, "", tags)); print(name, oid)
'@
$b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($py.Replace("`r`n", "`n")))
& ssh -n -T $Srv "python3 -I $R0/cli/mh.py $R0/bin2 $W stopall >/dev/null; rm -rf $W; python3 -I $R0/cli/mh.py $R0/bin2 $W relay-start 7447" | Out-Null
$ids = @{}; & ssh -n -T $Srv "echo $b64 | base64 -d > $W/pub.py; python3 -I $W/pub.py; echo '[]' > $W/arb.json; python3 -I $R0/cli/bcnp2p.py -d $W/v init --name v --relay ws://127.0.0.1:7447 --walletd http://127.0.0.1:9 --node 127.0.0.1:9081 --bin $R0/bin2 --arbiters $W/arb.json >/dev/null" | ForEach-Object { $f = $_ -split " "; if ($f.Count -eq 2) { $ids[$f[0]] = $f[1] } }
$tun = Start-Process ssh -ArgumentList "-N -L 17447:127.0.0.1:7447 $Srv" -WindowStyle Hidden -PassThru; Start-Sleep 3
function Gui($a) { $q = "--data `"$d\g`" --engine $a"; Start-Process "$PSScriptRoot\dist\BCNP2P.exe" -ArgumentList $q -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt"; [string](Get-Content "$d\o.txt" -Raw) }
function Run-Console($a) { (& ssh -n -T $Srv "python3 -I $R0/cli/bcnp2p.py -d $W/v $a 2>&1; true") -join "`n" }
Gui "setup ws://127.0.0.1:17447 127.0.0.1:9 http://127.0.0.1:9 `"$PSScriptRoot\node`" `"$d\arb.json`"" | Out-Null
$go = Gui "offers"; $co = Run-Console "offers"
foreach ($n in "good", "dust") { Check ($go.Contains($ids[$n]) -and $co.Contains($ids[$n])) "'$n' is listed by both engines" }
foreach ($n in "comma", "group", "exp", "under", "neg", "total") { Check (-not $go.Contains($ids[$n]) -and -not $co.Contains($ids[$n])) "'$n' is shown by neither engine" }
foreach ($n in "comma", "dust") { $g = Gui "take $($ids[$n].Substring(0, 12)) tb1qtestaddr"; $c = Run-Console "take $($ids[$n].Substring(0, 12)) --xaddr tb1qtestaddr"; Check ($g -notmatch "take sent" -and $c -notmatch "take sent") "'$n' cannot be taken: $($g.Trim())" }
foreach ($x in @("1000,5", "0.01"), @("1000", "0.00000043"), @("1e3", "0.01")) { $g = Gui "offer sell $($x[0]) BTC $($x[1]) tb1qtestaddr"; $c = Run-Console "offer --side sell --amount $($x[0]) --coin BTC --total $($x[1]) --xaddr tb1qtestaddr"; Check ($g -match "error" -and $c -match "error") "cannot be published: $($x[0]) BCN for $($x[1]) BTC" }
Stop-Process -Id $tun.Id; & ssh -n -T $Srv "python3 -I $R0/cli/mh.py $R0/bin2 $W stopall; rm -rf $W" | Out-Null
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
