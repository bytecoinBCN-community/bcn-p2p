# Main-network trial limits in the app's engine (no node, no relay, no wallet needed):
#   at most 50 000 BCN per trade, at most 50 trades (offers made + takes) in 24 hours; none of it on testnet.
# And the main-network build (dist-main): a new profile is on the main network, a profile saved as "test" is read as main.
#   powershell -File limits_test.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fails = 0
function Check($ok, $what) { if ($ok) { Write-Host "   [ok] $what" } else { Write-Host "   [FAIL] $what"; $script:fails++ } }
function Eng($exe, $d, $a) {
    $o = Join-Path $env:TEMP ("bcnp2p-lim-" + (Get-Random) + ".txt")
    Start-Process $exe -ArgumentList "--data `"$d`" --engine $a" -Wait -NoNewWindow -RedirectStandardOutput $o
    $r = (Get-Content $o -Raw -ErrorAction SilentlyContinue); Remove-Item $o -ErrorAction SilentlyContinue; if ($r) { $r.Trim() } else { "" }
}
function Profile($net) {
    $d = Join-Path $env:TEMP ("bcnp2p-lim-p" + (Get-Random)); New-Item -ItemType Directory -Force "$d\trades" | Out-Null
    # relays and node nobody answers at: an offer within the limits goes as far as publishing and fails there
    [IO.File]::WriteAllText("$d\settings.json", "{`"relays`":[`"ws://127.0.0.1:1`"],`"net`":`"$net`",`"walletd`":`"http://127.0.0.1:1`",`"node`":`"127.0.0.1:1`",`"arbiters`":`"$($d.Replace('\','\\'))\\arbiters.json`"}")
    [IO.File]::WriteAllText("$d\arbiters.json", "[]")
    $d
}
function Fill($d, $n, $role, $age = 0) {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - $age
    for ($i = 0; $i -lt $n; $i++) { $k = [guid]::NewGuid().ToString("N"); [IO.File]::WriteAllText("$d\trades\$k.json", "{`"key`":`"$k`",`"offer_id`":`"$k`",`"role`":`"$role`",`"state`":`"ABORTED`",`"amount`":`"1`",`"coin`":`"BTC`",`"total`":`"0.01`",`"created`":$now}") }
}
$tmp = @()
try {
    foreach ($b in @(@{ exe = "$root\dist\BCNP2P.exe"; name = "test build, net=main" }, @{ exe = "$root\dist-main\BCNP2P.exe"; name = "main build" })) {
        Write-Host "=== $($b.name)"
        $d = Profile "main"; $tmp += $d
        $o = Eng $b.exe $d "offer buy 50000.00000001 BTC 0.01"; Check ($o -match "over the limit: at most 50000 BCN") "50 000.00000001 BCN refused: $o"
        $o = Eng $b.exe $d "offer buy 50000 BTC 0.01"; Check ($o -notmatch "over the limit") "50 000 BCN passes the limits (stops later: $o)"
        Fill $d 30 "maker"; Fill $d 19 "taker"; Fill $d 150 "arbiter"; Fill $d 200 "maker" (86400 + 60)
        $o = Eng $b.exe $d "offer buy 10 BTC 0.01"; Check ($o -notmatch "over the limit") "49 trades today (+200 older, +150 as arbitrator): one more passes"
        Fill $d 1 "taker"
        $o = Eng $b.exe $d "offer buy 10 BTC 0.01"; Check ($o -match "over the limit: at most 50 trades") "50 trades today: the 51st refused: $o"
    }
    Write-Host "=== test build, net=test: no limits"
    $d = Profile "test"; $tmp += $d; Fill $d 150 "maker"
    $o = Eng "$root\dist\BCNP2P.exe" $d "offer buy 5000000 BTC 0.01"; Check ($o -notmatch "over the limit") "5 000 000 BCN with 150 trades today passes on testnet"
    Write-Host "=== main build: no test network"
    $d = Profile "test"; $tmp += $d
    $o = Eng "$root\dist-main\BCNP2P.exe" $d "offer buy 150000 BTC 0.01"; Check ($o -match "over the limit") "a profile saved as test is the main network in this build: $o"
    $d = Join-Path $env:TEMP ("bcnp2p-lim-new" + (Get-Random)); $tmp += $d
    $null = Eng "$root\dist-main\BCNP2P.exe" $d "whoami"
    $s = Get-Content "$d\settings.json" -Raw | ConvertFrom-Json
    Check ($s.net -eq "main" -and $s.node -match "node\.bytecoin\.community" -and $s.walletd -eq "bcn-wallet" -and ($s.relays -join ",") -notmatch "127\.0\.0\.1") "a new profile: main network, public main node, the wallet open in BCN Wallet ($($s.net), $($s.node), $($s.walletd))"
    $res = [Reflection.Assembly]::LoadFile("$root\dist-main\BCNP2P.exe").GetManifestResourceNames()
    Check (($res -contains "BcnP2P.main-arbiters.json") -and -not ($res -contains "BcnP2P.stand-arbiters.json")) "main build carries the main arbitrator list, not the stand's"
} finally { foreach ($d in $tmp) { Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue } }
Write-Host ("=== RESULT: " + $(if ($fails -eq 0) { "ALL OK" } else { "SOME CHECKS FAILED" }))
