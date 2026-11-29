# bcn-p2p cross-machine test, driven from the Windows PC. TEST ONLY.
# seller = 166 (testnet node + miner), buyer = Hyper-V VM on the PC, arbitrators + relay = VPS.
# Tunnels (started separately, see README): 166 and VM reach the VPS relay on 127.0.0.1:7447,
# the VM reaches the 166 testnet node on 127.0.0.1:9081. Nothing is exposed publicly.
param([string]$Vm = $env:BCNP2P_VM_IP)
$ErrorActionPreference = "Continue"
$Hosts = @{
    S = @{ ssh = @($env:BCNP2P_TEST_SRV); root = "/srv/hdd/tests/p2p-escrow"; work = "/srv/hdd/tests/p2p-escrow/multi" }
    B = @{ ssh = @("$($env:BCNP2P_VM_USER)@$Vm"); root = "/home/$($env:BCNP2P_VM_USER)/p2ptest"; work = "/home/$($env:BCNP2P_VM_USER)/p2ptest/multi" }
    A = @{ ssh = @("-i", $env:BCNP2P_STAND_KEY, $env:BCNP2P_STAND_SSH); root = "/root/p2ptest"; work = "/root/p2ptest/multi" }
}
$script:ok = $true

function Run($hk, [string]$cmd) {
    $o = & ssh -n -T @($Hosts[$hk].ssh) "$cmd 2>&1" 2>$null
    return ($o -join "`n")
}
function Mh($hk, [string]$a) { Run $hk "python3 -I $($Hosts[$hk].root)/cli/mh.py $($Hosts[$hk].root)/bin $($Hosts[$hk].work) $a" }
function P2p($hk, $who, [string]$a) {
    $o = Run $hk "python3 -I $($Hosts[$hk].root)/cli/bcnp2p.py -d $($Hosts[$hk].work)/$who $a"
    foreach ($l in ($o -split "`n")) { if ($l) { Write-Host "     $who@$hk> $l" } }
    return $o
}
function Check($cond, $what) {
    Write-Host ("   [{0}] {1}" -f $(if ($cond) { "ok" } else { "FAIL" }), $what)
    if (-not $cond) { $script:ok = $false }
}
function State($hk, $who, $key) {
    $o = Run $hk "python3 -I $($Hosts[$hk].root)/cli/bcnp2p.py -d $($Hosts[$hk].work)/$who status"
    foreach ($l in ($o -split "`n")) {
        if ($l.StartsWith($key.Substring(0, 12))) { $f = $l -split "\s+"; if ($f[1] -eq "arbiter") { return $f[2] } else { return $f[3] } }
    }
    return ""
}
function SyncAll {
    P2p S seller "sync" | Out-Null
    P2p B buyer "sync" | Out-Null
    P2p A arb1 "sync" | Out-Null
    P2p A arb2 "sync" | Out-Null
}
function SyncUntil([scriptblock]$cond, $what) {
    for ($i = 0; $i -lt 12; $i++) { SyncAll; if (& $cond) { Check $true $what; return } }
    Check $false $what
}
function Mine($n) { Mh S "mine $n $script:maddr 127.0.0.1:9081" | Out-Null; Start-Sleep 3 }

Write-Host "=== 0. infrastructure"
Write-Host "   " (Mh S "node-start")
$script:maddr = Mh S "wallet-start miner 9371 127.0.0.1:9081"
Mine 40
$saddr = Mh S "wallet-start seller 9372 127.0.0.1:9081"
$baddr = Mh B "wallet-start buyer 9373 127.0.0.1:9081"
for ($i = 0; $i -lt 60 -and [double](Mh S "bal 9371") -lt 3100; $i++) { Start-Sleep 2 }
Mh S "send 9371 $saddr 3000" | Out-Null
Mh S "send 9371 $baddr 10" | Out-Null
Mine 12; Start-Sleep 8
Write-Host "   seller (166):" (Mh S "bal 9372") "BCN; buyer (VM):" (Mh B "bal 9373") "BCN; VM sees height" (Mh B "height 9373")

Write-Host "=== 1. users on three machines, arbitrator list"
P2p S seller "init --name seller --relay ws://127.0.0.1:7447 --walletd http://127.0.0.1:9372 --node 127.0.0.1:9081 --bin $($Hosts.S.root)/bin --arbiters $($Hosts.S.work)/arbiters.json" | Out-Null
P2p B buyer "init --name buyer --relay ws://127.0.0.1:7447 --walletd http://127.0.0.1:9373 --node 127.0.0.1:9081 --bin $($Hosts.B.root)/bin --arbiters $($Hosts.B.work)/arbiters.json" | Out-Null
$arbs = @()
foreach ($a in "arb1", "arb2") {
    $j = (P2p A $a "init --name $a --relay ws://127.0.0.1:7447 --bin $($Hosts.A.root)/bin --arbiters $($Hosts.A.work)/arbiters.json") -split "`n" | Select-Object -Last 1
    $arbs += ($j | ConvertFrom-Json)
}
$list = "[" + (($arbs | ForEach-Object { '{"name":"' + $_.name + '","nostr":"' + $_.nostr + '","escrow":"' + $_.escrow + '"}' }) -join ",") + "]"
$b64 = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($list))
foreach ($hk in "S", "B", "A") { Run $hk "echo $b64 | base64 -d > $($Hosts[$hk].work)/arbiters.json" | Out-Null }

Write-Host "=== 2. scenario 1: seller (166) sells 1000 BCN for BTC, buyer (VM) takes, release"
$o = P2p S seller "offer --side sell --amount 1000 --coin BTC --total 0.0125 --xaddr tb1qmultihostseller"
$k1 = ($o -split "\s+")[1].TrimEnd(":")
$o = P2p B buyer "offers"
Check ($o -match $k1) "buyer on the VM sees the offer from 166 through the VPS relay"
P2p B buyer "take $($k1.Substring(0,10))" | Out-Null
SyncUntil { (State S seller $k1) -eq "READY" -and (State B buyer $k1) -eq "READY" } "escrow key ready on 166 and VM"
$ss = Run S "cat $($Hosts.S.work)/seller/trades/$k1.json" | ConvertFrom-Json
$bs = Run B "cat $($Hosts.B.work)/buyer/trades/$k1.json" | ConvertFrom-Json
Check ($ss.address -eq $bs.address -and $ss.sH -eq $bs.sH) "same escrow address on both machines"
Check ($ss.arb.name -eq $bs.arb.name) "same arbitrator on both machines ($($ss.arb.name))"
P2p S seller "chat $($k1.Substring(0,10)) hello-from-166" | Out-Null
$o = P2p B buyer "sync"
Check ($o -match "hello-from-166") "chat 166 -> VM delivered"
$b0 = [double](Mh B "bal 9373")
P2p S seller "deposit $($k1.Substring(0,10))" | Out-Null
Mine 10
SyncUntil { (State B buyer $k1) -eq "FUNDED" } "buyer's view-only wallet on the VM sees the deposit"
P2p B buyer "paid $($k1.Substring(0,10)) --xtxid btc-multi-1" | Out-Null
SyncUntil { (State S seller $k1) -eq "PAID" } "seller on 166 sees paid"
P2p S seller "release $($k1.Substring(0,10))" | Out-Null
SyncUntil { (State B buyer $k1) -eq "CLAIMABLE" } "buyer can claim"
P2p B buyer "claim $($k1.Substring(0,10))" | Out-Null
Mine 10; Start-Sleep 8
$got = [double](Mh B "bal 9373") - $b0
Check ($got -gt 999.99) "buyer on the VM received $got BCN"

Write-Host "=== 3. scenario 2: buyer (VM) is maker, seller (166) takes, dispute decided on the VPS"
$o = P2p B buyer "offer --side buy --amount 500 --coin GRAM --total 220"
$k2 = ($o -split "\s+")[1].TrimEnd(":")
P2p S seller "take $($k2.Substring(0,10)) --xaddr UQmultihostseller" | Out-Null
SyncUntil { (State S seller $k2) -eq "READY" -and (State B buyer $k2) -eq "READY" } "escrow key ready"
$ss = Run S "cat $($Hosts.S.work)/seller/trades/$k2.json" | ConvertFrom-Json
$arb = $ss.arb.name; $tid = $ss.trade_id
$b0 = [double](Mh B "bal 9373")
P2p S seller "deposit $($k2.Substring(0,10))" | Out-Null
Mine 10
SyncUntil { (State B buyer $k2) -eq "FUNDED" } "buyer sees deposit"
P2p B buyer "paid $($k2.Substring(0,10)) --xtxid gram-multi-2" | Out-Null
SyncUntil { (State S seller $k2) -eq "PAID" } "seller sees paid"
P2p B buyer "dispute $($k2.Substring(0,10)) --reason seller-silent" | Out-Null
SyncUntil { (State A $arb $tid) -eq "DISPUTE" } "arbitrator $arb on the VPS sees the dispute"
P2p A $arb "resolve $($tid.Substring(0,12)) buyer --note gram-tx-checked" | Out-Null
SyncUntil { (State B buyer $k2) -eq "CLAIMABLE" -and (State S seller $k2) -eq "LOST" } "buyer wins"
P2p B buyer "claim $($k2.Substring(0,10))" | Out-Null
Mine 10; Start-Sleep 8
$got = [double](Mh B "bal 9373") - $b0
Check ($got -gt 499.99) "buyer on the VM received $got BCN after dispute"

Write-Host "=== status"
P2p S seller "status" | Out-Null; P2p B buyer "status" | Out-Null; P2p A arb1 "status" | Out-Null; P2p A arb2 "status" | Out-Null
Write-Host ("=== RESULT: " + $(if ($script:ok) { "ALL OK" } else { "SOME CHECKS FAILED" }))
