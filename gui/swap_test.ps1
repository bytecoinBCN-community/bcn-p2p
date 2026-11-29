# Swap trades (proto "swap"): two GUI engines on this PC, each driving its own BasicSwap on 166. TEST ONLY.
# Needs on 166: the BasicSwap serve env (basicswap-bcn/tests/test_bcn_serve.py, API on 1800 and 1801) and a
# test relay; and a tunnel: ssh -N -L 7447:127.0.0.1:7447 -L 1800:127.0.0.1:1800 -L 1801:127.0.0.1:1801 user@test-server
# -Scenarios: 1,2 = completed swaps (default); 3,4 = refund paths (BasicSwap debug mode, offers locked by 32 blocks):
#   3: the BCN seller's BasicSwap stops after BTC is locked -> the buyer refunds its BTC
#   4: the BCN seller locks BCN wrongly -> both refund
param([string]$Data = "$env:TEMP\bcnp2p-swaptest", [string]$Srv = $env:BCNP2P_TEST_SRV, [string]$Scenarios = "1,2")
$Run = @($Scenarios -split "[,\s]+" | Where-Object { $_ } | ForEach-Object { [int]$_ })
$ErrorActionPreference = "Continue"
$R = "/srv/hdd/tests/p2p-escrow"; $W = "$R/swaptest"
$Exe = "$PSScriptRoot\dist\BCNP2P.exe"
$script:ok = $true

function Remote([string]$cmd) { ((& ssh -n -T $Srv "$cmd 2>&1" 2>$null) -join "`n") }
function Eng($who, [string[]]$a) {
    $out = "$Data\out-$who.txt"
    Start-Process -FilePath $Exe -ArgumentList (@("--data", "`"$Data\$who`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -Wait -NoNewWindow -RedirectStandardOutput $out | Out-Null
    $o = (Get-Content $out -Raw -Encoding UTF8); if ($o -eq $null) { $o = "" }
    foreach ($l in ($o -split "`r?`n")) { if ($l) { Write-Host "     $who> $l" } }
    $o
}
function Check($cond, $what) { Write-Host ("   [{0}] {1}" -f $(if ($cond) { "ok" } else { "FAIL" }), $what); if (-not $cond) { $script:ok = $false } }
function State($who, $key) { foreach ($l in ((Eng $who @("status")) -split "`r?`n")) { if ($l.StartsWith($key.Substring(0, 12))) { return ($l -split "\s+")[3] } }; "" }
function Bsx($port, $path) { Invoke-RestMethod -Uri "http://127.0.0.1:$port/json/$path" -Method Post -Body "{}" -ContentType "application/json" }
function Bal($port, $coin) { $w = Bsx $port "wallets/$coin"; [double]$w.balance + [double]$w.unconfirmed }
function Until([scriptblock]$cond, $what, $secs = 420) {
    $t0 = Get-Date
    while (((Get-Date) - $t0).TotalSeconds -lt $secs) { Eng A @("sync") | Out-Null; Eng B @("sync") | Out-Null; if (& $cond) { Check $true $what; return $true }; Start-Sleep 5 }
    Check $false $what; return $false
}

Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data | Out-Null
Write-Host "=== 0. relay on 166, BasicSwap A (1800) and B (1801) through the tunnel"
Remote "python3 -I $R/cli/mh.py $R/bin2 $W stopall; rm -rf $W" | Out-Null
Write-Host "   " (Remote "python3 -I $R/cli/mh.py $R/bin2 $W relay-start 7447")
foreach ($p in 1800, 1801) { $v = Bsx $p "wallets/bcn"; Check ($v.balance -ne $null) "BasicSwap on $p answers (BCN balance $($v.balance))" }
foreach ($w in "A", "B") {
    Eng $w @("setup", "ws://127.0.0.1:7447", "127.0.0.1:9081", "http://127.0.0.1:9", "$PSScriptRoot\node", "$Data\arbiters.json") | Out-Null
}
Eng A @("bsx", "http://127.0.0.1:1800") | Out-Null; Eng B @("bsx", "http://127.0.0.1:1801") | Out-Null

# 1: selling BCN at the Nov 2026 market price, below 1 satoshi per BCN (needs basicswap-bcn's rate_precision.py)
foreach ($sc in @(@{ n = 1; maker = "A"; mport = 1800; taker = "B"; tport = 1801; side = "sell"; amt = "2500000"; tot = "0.0017" },
                  @{ n = 2; maker = "B"; mport = 1801; taker = "A"; tport = 1800; side = "buy"; amt = "2000"; tot = "0.03" })) {
    if ($Run -notcontains $sc.n) { continue }
    $what = if ($sc.side -eq "sell") { "sells" } else { "buys" }
    Write-Host "=== $($sc.n). $($sc.maker) $what $($sc.amt) BCN for $($sc.tot) BTC by atomic swap, $($sc.taker) takes"
    $m0 = Bal $sc.mport "bcn"; $t0 = Bal $sc.tport "bcn"
    $o = Eng $sc.maker @("offer", $sc.side, $sc.amt, "BTC", $sc.tot, "-", "swap")
    $k = (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
    Check ($k.Length -eq 32) "maker publishes the swap offer (BasicSwap offer + Nostr)"
    $seen = $false
    for ($i = 0; $i -lt 20 -and -not $seen; $i++) { $l = Eng $sc.taker @("offers"); $seen = $l -match "$k.*\[swap v1\]"; if (-not $seen) { Start-Sleep 3 } }
    Check $seen "taker lists it as swap v1, supported (BasicSwap address set)"
    $took = $false
    for ($i = 0; $i -lt 20 -and -not $took; $i++) { $l = Eng $sc.taker @("take", $k.Substring(0, 10)); $took = $l -match "take sent"; if (-not $took) { Start-Sleep 6 } }
    Check $took "taker bids through its BasicSwap (after the offer reached it over BasicSwap's network)"
    Until { (State $sc.maker $k) -eq "SWAP_BID" -or (State $sc.maker $k) -like "SWAP_*LOCK" -or (State $sc.maker $k) -eq "SWAP_DONE" } "maker sees the bid" 120 | Out-Null
    Until { (State $sc.taker $k) -eq "SWAP_DONE" -and (State $sc.maker $k) -eq "SWAP_DONE" } "both engines reach SWAP_DONE" | Out-Null
    Start-Sleep 20
    $m1 = Bal $sc.mport "bcn"; $t1 = Bal $sc.tport "bcn"; $a = [double]$sc.amt
    if ($sc.side -eq "sell") { Check ($m0 - $m1 -ge $a - 0.1 -and $t1 - $t0 -ge $a - 0.1) "BCN moved maker -> taker: maker -$([math]::Round($m0-$m1,4)), taker +$([math]::Round($t1-$t0,4))" }
    else { Check ($t0 - $t1 -ge $a - 0.1 -and $m1 - $m0 -ge $a - 0.1) "BCN moved taker -> maker: taker -$([math]::Round($t0-$t1,4)), maker +$([math]::Round($m1-$m0,4))" }
}
# Refund paths: A buys BCN (A locks BTC first: BasicSwap's leader), B sells (follower), with a BasicSwap debug type on B's bid.
foreach ($sc in @(@{ n = 3; dbg = 1; what = "B's BasicSwap stops after A's BTC lock (as if B went away)" },
                  @{ n = 4; dbg = 5; what = "B locks BCN wrongly, A refuses it" })) {
    if ($Run -notcontains $sc.n) { continue }
    Write-Host "=== $($sc.n). refund: A buys 2000 BCN for 0.03 BTC, lock 32 blocks; $($sc.what)"
    $a0 = Bal 1800 "btc"; $b0 = Bal 1801 "bcn"
    $env:BCNP2P_SWAP_LOCK_BLOCKS = "32"
    $o = Eng A @("offer", "buy", "2000", "BTC", "0.03", "-", "swap")
    Remove-Item Env:BCNP2P_SWAP_LOCK_BLOCKS
    $k = (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
    Check ($k.Length -eq 32) "A publishes the swap offer"
    $env:BCNP2P_SWAP_DEBUGIND = "$($sc.dbg)"
    $took = $false
    for ($i = 0; $i -lt 20 -and -not $took; $i++) { $l = Eng B @("take", $k.Substring(0, 10)); $took = $l -match "take sent"; if (-not $took) { Start-Sleep 6 } }
    Remove-Item Env:BCNP2P_SWAP_DEBUGIND
    Check $took "B bids (debug type $($sc.dbg))"
    $seen = @{ A = @{}; B = @{} }
    $ok3 = Until { $sa = State A $k; $sb = State B $k; $seen.A[$sa] = 1; $seen.B[$sb] = 1
        if ($sc.n -eq 3) { $sa -eq "SWAP_REFUNDED" } else { $sa -eq "SWAP_REFUNDED" -and $sb -eq "SWAP_REFUNDED" } } "refund finished (A$(if ($sc.n -eq 4) { ' and B' }) SWAP_REFUNDED)" 1500
    Write-Host "     A went through: $($seen.A.Keys -join ', ')"; Write-Host "     B went through: $($seen.B.Keys -join ', ')"
    Check ($seen.A.ContainsKey("SWAP_ALOCK")) "A's panel showed the BTC lock"
    Check ($seen.A.ContainsKey("SWAP_REFUNDING")) "A's panel showed the refund in progress"
    if ($sc.n -eq 4) { Check ($seen.B.ContainsKey("SWAP_BLOCK")) "B's panel showed the BCN lock" }
    Start-Sleep 20
    $a1 = Bal 1800 "btc"; $b1 = Bal 1801 "bcn"
    Check ([math]::Abs($a0 - $a1) -lt 0.001) "A's BTC came back: $([math]::Round($a1 - $a0, 8)) BTC (fees)"
    Check ([math]::Abs($b0 - $b1) -lt 0.1) "B's BCN $(if ($sc.n -eq 4) { 'came back' } else { 'never left' }): $([math]::Round($b1 - $b0, 4)) BCN"
    Write-Host "     A: $((Eng A @('status')) -split "`r?`n" | Where-Object { $_ -match $k.Substring(0, 12) })"
}
Write-Host "=== status"; Eng A @("status") | Out-Null; Eng B @("status") | Out-Null
Remote "python3 -I $R/cli/mh.py $R/bin2 $W stopall" | Out-Null
Write-Host ("=== RESULT: " + $(if ($script:ok) { "ALL OK" } else { "SOME CHECKS FAILED" }))
