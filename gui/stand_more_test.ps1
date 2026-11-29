# More trades against the public TEST stand, one case per run (run the cases side by side). TEST ONLY.
#  R   new A sells, new B buys: syncs killed at random moments, B's data folder moved mid-trade, A's relay dead
#      when it releases (message waits), B's claim killed and repeated
#  O   A starts on the released 0.1.0 archive and goes on with this build in the same data folder (update
#      mid-trade); B on this build
#  C1  this build sells, the console engine on the VPS buys
#  C2  the console engine on the VPS sells with its clock 30 min behind, this build buys; a console clock 30 min
#      ahead cannot publish an offer
param([Parameter(Mandatory)][ValidatePattern("^(R|O|C1|C2|K|A|X|D|P\d)$")][string]$Case,
      [string]$Relay = "wss://p2p-test.bytecoin.community/relay", [string]$Node = "https://p2p-test.bytecoin.community:443",
      [string]$Faucet = "https://p2p-test.bytecoin.community/faucet", [string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY)
$ErrorActionPreference = "Continue"; $script:good = $true; $procs = @()
$Data = "$env:TEMP\bcnp2p-more-$Case"; $Bin = "$PSScriptRoot\node"; $New = "$PSScriptRoot\dist\BCNP2P.exe"
$Vd = "/tmp/bcnp2p-more-$Case"; $rnd = New-Object Random
function Check($c, $what) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $what); if (-not $c) { $script:good = $false } }
function Say($s) { Write-Host "$(Get-Date -Format HH:mm:ss) $s" }
function V([string]$cmd) { for ($i = 0; $i -lt 4; $i++) { $o = & ssh -n -T -o BatchMode=yes -o ConnectTimeout=20 -i $Key $Vps $cmd; if ($LASTEXITCODE -ne 255) { return $o }; Start-Sleep 10 }; $o }   # 255: ssh could not connect
function VU([string]$cmd) { V "runuser -u bcnp2ptest -- bash -c '$cmd'" }   # no double quotes in $cmd: PowerShell 5 breaks them on the way to ssh
function VS([string]$script) { for ($i = 0; $i -lt 4; $i++) { $o = $script | & ssh -T -o BatchMode=yes -o ConnectTimeout=20 -i $Key $Vps "sed '1s/^\xEF\xBB\xBF//' | tr -d '\r' | runuser -u bcnp2ptest -- bash -s"; if ($LASTEXITCODE -ne 255) { return $o }; Start-Sleep 10 }; $o }

# a party: @{ n = name; kind = gui | cli; exe; data; port }
function Eng($p, [string[]]$a, [int]$killMs = 0, [string]$shift = $null) {
    if ($p.kind -eq "cli") {
        $py = if ($p.skew) { "$Vd/skew.py $($p.skew)" } else { "$Vd/bcnp2p.py" }
        $o = (VU "cd $Vd && python3 -I $py -d $Vd/$($p.n) $($a -join ' ') 2>&1") -join "`n"
    } else {
        $out = "$Data\out-$($p.n).txt"; $sh = if ($shift) { $shift } else { $p.shift }; if ($sh) { $env:BCNP2P_TIME_SHIFT = $sh }
        $pr = Start-Process -FilePath $p.exe -ArgumentList (@("--data", "`"$($p.data)`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -NoNewWindow -RedirectStandardOutput $out -PassThru
        if ($killMs -gt 0) { if (-not $pr.WaitForExit($killMs)) { $pr.Kill(); Write-Host "     $($p.n)> (killed after $killMs ms)" } }
        $pr.WaitForExit(); Remove-Item Env:BCNP2P_TIME_SHIFT -ErrorAction SilentlyContinue; $o = Get-Content $out -Raw -Encoding UTF8
    }
    if ($o -eq $null) { $o = "" }
    foreach ($l in ($o -split "`r?`n")) { if ($l) { Write-Host "     $($p.n)> $l" } }; $o
}
function State($p, $k) { foreach ($l in ((Eng $p @("status")) -split "`r?`n")) { if ($l.StartsWith($k.Substring(0, 12))) { return ($l -split "\s+")[3] } }; "" }
function Rpc($p, $m) {
    $body = "{`"jsonrpc`":`"2.0`",`"id`":1,`"method`":`"$m`",`"params`":{}}"
    if ($p.kind -eq "cli") { return ((VS "curl -s -m 20 -d '$body' http://127.0.0.1:$($p.port)/json_rpc") -join "" | ConvertFrom-Json).result }
    (Invoke-RestMethod -Uri "http://127.0.0.1:$($p.port)/json_rpc" -Method Post -Body $body -ContentType "application/json" -TimeoutSec 20).result
}
function Bal($p) { $b = Rpc $p "get_balance"; ($b.spendable + $b.locked_or_unconfirmed) / 1e8 }
function Sync($p) { if ($script:killSyncs -and $p.kind -eq "gui" -and $rnd.Next(0, 10) -lt 4) { Eng $p @("sync") (500 + $rnd.Next(0, 5500)) | Out-Null } else { Eng $p @("sync") | Out-Null } }
function Until([scriptblock]$c, $what, $secs = 1800) {
    $t0 = Get-Date
    while (((Get-Date) - $t0).TotalSeconds -lt $secs) { Sync $script:S; Sync $script:B; if (& $c) { Check $true $what; return $true }; Start-Sleep 5 }
    Check $false $what; $false
}
function WaitSpendable($p, $amt) { $t0 = Get-Date; while ((((Rpc $p "get_balance").spendable) -lt $amt * 1e8) -and ((Get-Date) - $t0).TotalSeconds -lt 2400) { Start-Sleep 15 }; ((Rpc $p "get_balance").spendable) -ge $amt * 1e8 }

function GuiParty($n, $exe, $bin, $port) {
    $p = @{ n = $n; kind = "gui"; exe = $exe; data = "$Data\$n"; port = $port }
    New-Item -ItemType Directory -Force "$Data\wd-$n" | Out-Null
    $mn = (& "$bin\walletd.exe" --create-mnemonic | Select-Object -Last 1).Trim()
    $in = "$Data\$n.in"; [IO.File]::WriteAllText($in, "$mn`n`nx`nx`n")
    & cmd /c "`"$bin\walletd.exe`" --net=test --wallet-file=$Data\$n.wallet --create-wallet --data-folder=$Data\wd-$n < $in" | Out-Null
    [IO.File]::WriteAllText($in, "x`n`n")
    $script:procs += Start-Process "$bin\walletd.exe" -ArgumentList "--net=test --wallet-file=$Data\$n.wallet --data-folder=$Data\wd-$n --bytecoind-remote-address=$Node --walletd-bind-address=127.0.0.1:$port" -RedirectStandardInput $in -RedirectStandardOutput "$Data\$n.log" -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 60; $i++) { try { $p.addr = (Rpc $p "get_addresses").addresses[0]; if ($p.addr) { break } } catch { }; Start-Sleep 1 }
    Eng $p @("setup", $Relay, $Node, "http://127.0.0.1:$port", $bin, "$Data\arbiters.json") | Out-Null
    $p
}
function CliParty($n, $port, $skew = 0) {
    $p = @{ n = $n; kind = "cli"; port = $port; skew = $skew }
    VS @"
cd $Vd; W=/opt/bcn-p2p-test/bin/walletd; mkdir -p wd-$n
mn=`$(`$W --create-mnemonic | tail -1)
printf '%s\n\nx\nx\n' "`$mn" | `$W --net=test --wallet-file=$Vd/$n.wallet --create-wallet --data-folder=$Vd/wd-$n >/dev/null 2>&1
printf 'x\n\n' > $Vd/$n.in
setsid nohup `$W --net=test --wallet-file=$Vd/$n.wallet --data-folder=$Vd/wd-$n --bytecoind-remote-address=127.0.0.1:9081 --walletd-bind-address=127.0.0.1:$port < $Vd/$n.in > $Vd/$n.log 2>&1 &
"@ | Out-Null
    for ($i = 0; $i -lt 60; $i++) { try { $p.addr = (Rpc $p "get_addresses").addresses[0]; if ($p.addr) { break } } catch { }; Start-Sleep 1 }
    Eng $p @("init", "--name", "more-$Case-$n", "--relay", "ws://127.0.0.1:7447", "--walletd", "http://127.0.0.1:$port", "--node", "127.0.0.1:9081", "--bin", "/opt/bcn-p2p-test/bin", "--net", "test", "--arbiters", "/var/lib/bcn-p2p-test/arbiters.json") | Out-Null
    $p
}
function Fund($p) { $r = Invoke-RestMethod -Uri $Faucet -Method Post -Body "{`"address`":`"$($p.addr)`"}" -ContentType "application/json"; Check ($r.sent -eq 3000) "$($p.n): faucet sent $($r.sent) test BCN" }
function Offer($p) {
    $o = if ($p.kind -eq "cli") { Eng $p @("offer", "--side", "sell", "--amount", "1000", "--coin", "BTC", "--total", "0.01", "--xaddr", "tb1qmoretest$Case") } else { Eng $p @("offer", "sell", "1000", "BTC", "0.01", "tb1qmoretest$Case") }
    (($o -split "`r?`n" | Where-Object { $_ -match "^offer " }) -split "\s+")[1].TrimEnd(":")
}
function Take($p, $k) { if ($p.kind -eq "cli") { Eng $p @("take", $k.Substring(0, 10)) | Out-Null } else { Eng $p @("take", $k.Substring(0, 10)) | Out-Null } }
function Paid($p, $k) { if ($p.kind -eq "cli") { Eng $p @("paid", $k, "--xtxid", "test-more-$Case") | Out-Null } else { Eng $p @("paid", $k, "test-more-$Case") | Out-Null } }

try {
    Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data | Out-Null
    # its own copy of the exe: a build during the hour-long run must not find dist\BCNP2P.exe in use
    Copy-Item $New "$Data\BCNP2P.exe"; $New = "$Data\BCNP2P.exe"
    [IO.File]::WriteAllText("$Data\arbiters.json", ((V "cat /var/lib/bcn-p2p-test/arbiters.json") -join "`n"))
    if ($Case -like "C*") {
        V "rm -rf $Vd; mkdir -p $Vd; chown bcnp2ptest $Vd" | Out-Null
        & scp -q -o BatchMode=yes -i $Key "$PSScriptRoot\..\cli\bcnp2p.py" "$PSScriptRoot\..\cli\nostr.py" "${Vps}:$Vd/"
        # the console with a shifted clock: everything it does sees time.time() + N seconds
        $sk = "import sys, time, runpy`nreal = time.time; d = float(sys.argv.pop(1)); time.time = lambda: real() + d`nsys.argv[0] = '$Vd/bcnp2p.py'; runpy.run_path('$Vd/bcnp2p.py', run_name='__main__')`n"
        [IO.File]::WriteAllText("$Data\skew.py", $sk); & scp -q -o BatchMode=yes -i $Key "$Data\skew.py" "${Vps}:$Vd/"
        V "chown -R bcnp2ptest $Vd" | Out-Null
    }
    if ($Case -eq "A") {
        # an arbitrator with real keys that nobody runs: the only one on both parties' lists
        $fa = @{ n = "fakearb"; kind = "gui"; exe = $New; data = "$Data\fakearb" }
        Eng $fa @("setup", "ws://127.0.0.1:9", "127.0.0.1:9", "http://127.0.0.1:9", $Bin, "$Data\none.json") | Out-Null
        $w = (Eng $fa @("whoami")) | ConvertFrom-Json
        [IO.File]::WriteAllText("$Data\arbiters.json", "[{`"name`":`"test-down`",`"nostr`":`"$($w.nostr)`",`"escrow`":`"$($w.escrow)`"}]")
    }
    Say "=== $Case. parties"
    switch ($Case) {
        "R" { $S = GuiParty "A" $New $Bin 9481; $B = GuiParty "B" $New $Bin 9482 }
        "O" {
            $old = "$env:TEMP\bcnp2p-old"; if (-not (Test-Path "$old\BCNP2P-0.1.0-test-win-portable\BCNP2P.exe")) { Expand-Archive "$PSScriptRoot\release\BCNP2P-0.1.0-test-win-portable.zip" $old -Force }
            $S = GuiParty "A" "$old\BCNP2P-0.1.0-test-win-portable\BCNP2P.exe" "$old\BCNP2P-0.1.0-test-win-portable\node" 9483; $B = GuiParty "B" $New $Bin 9484 }
        "C1" { $S = GuiParty "A" $New $Bin 9485; $B = CliParty "cb" 9491 }
        "C2" { $S = CliParty "cs" 9492 -1800; $B = GuiParty "B" $New $Bin 9486 }
        { $_ -like "P*" } { $n = [int]$Case.Substring(1); $S = GuiParty "A" $New $Bin (9500 + 2 * $n); $B = GuiParty "B" $New $Bin (9501 + 2 * $n) }
        "A" { $S = GuiParty "A" $New $Bin 9489; $B = GuiParty "B" $New $Bin 9490 }
        "X" { $S = GuiParty "A" $New $Bin 9495; $B = GuiParty "B" $New $Bin 9496 }
        "D" { $S = GuiParty "A" $New $Bin 9497; $B = GuiParty "B" $New $Bin 9498 }
        "K" { $S = GuiParty "A" $New $Bin 9487; $S.shift = "+12m"; $B = GuiParty "B" $New $Bin 9488; $B.shift = "-12m" }
    }
    Check ($S.addr -and $B.addr) "both wallets run ($($S.kind) seller, $($B.kind) buyer)"
    if ($Case -eq "A") {
        $k = Offer $S; Check ([bool]$k) "offer $k (no coins needed: nothing is locked before the arbitrator answers)"
        $t0 = Get-Date; while (-not ((Eng $B @("offers")) -match $k.Substring(0, 12)) -and ((Get-Date) - $t0).TotalSeconds -lt 60) { Start-Sleep 5 }
        Take $B $k
        Until { (State $S $k) -eq "TAKEN" -and (State $B $k) -eq "TAKEN" } "both wait for the arbitrator (TAKEN)" 120 | Out-Null
        Start-Sleep 90; Sync $S; Sync $B
        Check ((State $S $k) -eq "TAKEN" -and (State $B $k) -eq "TAKEN") "1.5 min later: still waiting, nothing aborted early"
        $o1 = Eng $S @("sync") 0 "+61m"; $o2 = Eng $B @("sync") 0 "+61m"
        Check ((State $S $k) -eq "ABORTED" -and (State $B $k) -eq "ABORTED") "an hour later: both ABORTED"
        Check ("$o1$o2" -match "arbitrator did not answer.*no coins were locked") "the reason is said: the arbitrator did not answer, no coins locked"
        $o = Eng $S @("deposit", $k); Check ($o -match "error") "no deposit is possible on an aborted trade"
        throw "case-done"
    }
    Fund $S
    if ($Case -eq "C2") {
        $f = CliParty "cf" 9493 1800
        $o = Eng $f @("offer", "--side", "sell", "--amount", "1000", "--coin", "BTC", "--total", "0.01", "--xaddr", "tb1qahead")
        Check ($o -match "no relay accepted") "a clock 30 min ahead: the offer is refused by the relay ($($o.Trim()))"
    }
    Say "waiting for the faucet BCN"
    Check (WaitSpendable $S 3000) "seller's BCN spendable"
    $script:killSyncs = $Case -eq "R"
    $k = Offer $S; Check ([bool]$k) "offer $k"
    $t0 = Get-Date; while (-not ((Eng $B @("offers")) -match $k.Substring(0, 12)) -and ((Get-Date) - $t0).TotalSeconds -lt 60) { Start-Sleep 5 }
    Check ((Eng $B @("offers")) -match $k.Substring(0, 12)) "the buyer sees the offer"
    Take $B $k
    if (-not (Until { (State $S $k) -eq "READY" -and (State $B $k) -eq "READY" } "escrow key ready" 400)) { throw "no escrow" }
    Eng $S @("deposit", $k) | Out-Null
    Check ((State $S $k) -eq "LOCKED") "seller locked 1000 BCN"
    if ($Case -eq "O") { $S.exe = $New; Say "seller updates to this build mid-trade (same data folder)" }
    if (-not (Until { (State $B $k) -eq "FUNDED" } "the buyer sees the confirmed deposit")) { throw "not funded" }
    if ($Case -eq "R") {
        Get-Process walletd -ErrorAction SilentlyContinue | Where-Object { $_.Path -and (Get-CimInstance Win32_Process -Filter "ProcessId=$($_.Id)").CommandLine -match [regex]::Escape("$Data\B\") } | Stop-Process -Force
        try { Move-Item "$Data\B" "$Data\B-moved" -ErrorAction Stop; $B.data = "$Data\B-moved"; Check $true "B's data folder moved to another place" } catch { Check $false "B's data folder moved: $_" }
        Check ((State $B $k) -eq "FUNDED") "B goes on from the moved folder"
    }
    if ($Case -eq "D") {
        # the buyer says "paid" but pays nothing; the seller opens a dispute, the stand arbitrator decides for the seller
        Paid $B $k
        if (-not (Until { (State $S $k) -eq "PAID" } "the seller sees 'paid'" 300)) { throw "no paid" }
        $s1 = Bal $S
        Eng $S @("dispute", $k, "stand test: no payment came") | Out-Null
        Check ((State $S $k) -eq "DISPUTE") "seller opened a dispute"
        $tr = Get-Content "$($S.data)\trades\$k.json" -Raw | ConvertFrom-Json; $arb = $tr.arb.name -replace "test-", ""; Start-Sleep 30
        $res = V "runuser -u bcnp2ptest -- python3 -I /opt/bcn-p2p-test/bcnp2p.py -d /var/lib/bcn-p2p-test/$arb resolve $($tr.trade_id.Substring(0, 12)) seller --note stand-test"
        Check ("$res" -match "resolved for the seller") "the stand arbitrator $arb decides for the seller"
        if (-not (Until { (State $S $k) -eq "CLAIMABLE" } "the seller can take the BCN back" 300)) { throw "no refund" }
        Check ((State $B $k) -eq "LOST") "the buyer's trade says LOST"
        $t0 = Get-Date; while ((State $S $k) -ne "DONE" -and ((Get-Date) - $t0).TotalSeconds -lt 1800) { Eng $S @("claim", $k) | Out-Null; if ((State $S $k) -ne "DONE") { Start-Sleep 30 } }
        Check ((State $S $k) -eq "DONE") "seller took the BCN back"
        $t0 = Get-Date; while (((Bal $S) - $s1 -lt 999) -and ((Get-Date) - $t0).TotalSeconds -lt 900) { Start-Sleep 10 }
        $back = (Bal $S) - $s1; Check ($back -gt 999.9 -and $back -le 1000) "seller got $back BCN back, once"
        throw "case-done"
    }
    if ($Case -eq "X") {
        # the buyer cancels after the deposit: the seller takes the BCN back
        $s1 = Bal $S; Eng $B @("cancel", $k) | Out-Null
        Check ((State $B $k) -eq "CANCELLED") "buyer cancelled"
        if (-not (Until { (State $S $k) -eq "CLAIMABLE" } "the seller can take the BCN back" 300)) { throw "no refund" }
        $t0 = Get-Date; while ((State $S $k) -ne "DONE" -and ((Get-Date) - $t0).TotalSeconds -lt 1800) { Eng $S @("claim", $k) | Out-Null; if ((State $S $k) -ne "DONE") { Start-Sleep 30 } }
        Check ((State $S $k) -eq "DONE") "seller took the BCN back"
        $t0 = Get-Date; while (((Bal $S) - $s1 -lt 999) -and ((Get-Date) - $t0).TotalSeconds -lt 900) { Start-Sleep 10 }
        $back = (Bal $S) - $s1; Check ($back -gt 999.9 -and $back -le 1000) "seller got $back BCN back, once"
        throw "case-done"
    }
    Paid $B $k
    if (-not (Until { (State $S $k) -eq "PAID" } "the seller sees 'paid'" 300)) { throw "no paid" }
    if ($Case -eq "K") {
        # the seller's side 4 days later: its last message ('locked') goes out again; the buyer, already further, must ignore it
        # (not by moving the clock 4 days on: then the new record is 'from the future' and relays refuse it)
        $f = "$($S.data)\trades\$k.json"; $j = Get-Content $f -Raw | ConvertFrom-Json; foreach ($q in $j.sent.PSObject.Properties) { $q.Value.at = $q.Value.at - 4 * 86400 }; [IO.File]::WriteAllText($f, ($j | ConvertTo-Json -Depth 30 -Compress))
        $o = Eng $S @("sync"); Check ($o -match "published again") "seller silent for 4 days: 'locked' published again"
        Start-Sleep 20; Eng $B @("sync") | Out-Null; Check ((State $B $k) -eq "PAID") "the buyer ignores the repeat, stays PAID"
    }
    $b0 = Bal $B
    if ($Case -eq "R") {
        $sf = "$($S.data)\settings.json"; $js = Get-Content $sf -Raw; [IO.File]::WriteAllText($sf, $js.Replace($Relay, "ws://127.0.0.1:9"))
        Eng $S @("release", $k) | Out-Null
        $t = Get-Content "$($S.data)\trades\$k.json" -Raw | ConvertFrom-Json
        Check ($t.state -eq "RELEASED" -and @($t.outbox).Count -eq 1) "relay dead on release: RELEASED, the share waits"
        Start-Sleep 60; Eng $B @("sync") | Out-Null; Check ((State $B $k) -eq "PAID") "the buyer has nothing yet"
        [IO.File]::WriteAllText($sf, $js)
    } else { Eng $S @("release", $k) | Out-Null }
    if (-not (Until { (State $B $k) -eq "CLAIMABLE" } "the buyer can claim" 600)) { throw "not claimable" }
    if ($Case -eq "R") {
        Eng $B @("claim", $k) 7000 | Out-Null
        Get-Process walletd -ErrorAction SilentlyContinue | Where-Object { (Get-CimInstance Win32_Process -Filter "ProcessId=$($_.Id)").CommandLine -match [regex]::Escape("$Data\B-moved\") } | Stop-Process -Force
        Say "claim killed after 7 s, state $(State $B $k)"
        $t0 = Get-Date; while ((State $B $k) -ne "DONE" -and ((Get-Date) - $t0).TotalSeconds -lt 1800) { Eng $B @("claim", $k) | Out-Null; Start-Sleep 30 }
    } else { Eng $B @("claim", $k) | Out-Null }
    Check ((State $B $k) -eq "DONE") "the buyer claimed"
    $t0 = Get-Date; while (((Bal $B) - $b0 -lt 999) -and ((Get-Date) - $t0).TotalSeconds -lt 900) { Start-Sleep 10 }
    Start-Sleep 30; $got = (Bal $B) - $b0
    Check ($got -gt 999.9 -and $got -le 1000) "the buyer received $got BCN, once"
    Until { (State $S $k) -match "DONE|CLOSED" } "the seller sees the trade finished" 300 | Out-Null
} catch { if ("$_" -ne "case-done") { Check $false "stopped: $_" } }
finally {
    foreach ($p in $procs) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    Get-Process walletd -ErrorAction SilentlyContinue | Where-Object { (Get-CimInstance Win32_Process -Filter "ProcessId=$($_.Id)").CommandLine -match [regex]::Escape($Data) } | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($Case -like "C*") { V "pkill -u bcnp2ptest -f '$Vd/' ; sleep 2; rm -rf $Vd" | Out-Null }
}
Write-Host ("=== $Case RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
