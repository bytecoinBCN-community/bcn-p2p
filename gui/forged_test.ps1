# Forged and out-of-place protocol messages (the Haveno lesson): a trade must only move on messages from
# its own counterparty or arbitrator, for this trade, in a state where that message makes sense. TEST ONLY.
# The attacker is cli/forge.py on 166; the victim is the console engine on 166 (-Victim py) or this
# PC's GUI engine (-Victim gui). Each scenario writes a trade in a given state straight into the
# victim's data, delivers one message through the test relay, syncs and checks the state.
# Needs on 166: $R/cli with forge.py, $R/bin2/bcn-escrow; for -Victim gui a tunnel:
#   ssh -N -L 7447:127.0.0.1:7447 user@test-server
param([ValidateSet("py", "gui")][string]$Victim = "py", [string]$Data = "$env:TEMP\bcnp2p-forged", [string]$Srv = $env:BCNP2P_TEST_SRV)
$ErrorActionPreference = "Continue"
$R = "/srv/hdd/tests/p2p-escrow"; $W = "$R/forgedtest"
$Exe = "$PSScriptRoot\dist\BCNP2P.exe"
$Relay = "ws://127.0.0.1:7447"
$script:ok = $true

function Remote([string]$cmd) { ((& ssh -n -T $Srv "$cmd 2>&1" 2>$null) -join "`n") }
function B64([string]$s) { "b64:" + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($s)) }
function Forge([string[]]$a) { Remote ("python3 -I $R/cli/forge.py " + (($a | ForEach-Object { if ($_ -match '^[\w:/\.\-]+$') { $_ } else { B64 $_ } }) -join " ")) }
function Check($cond, $what) { Write-Host ("   [{0}] {1}" -f $(if ($cond) { "ok" } else { "FAIL" }), $what); if (-not $cond) { $script:ok = $false } }
function Key { (Forge @("keys")) | ConvertFrom-Json }
function Hex([int]$n) { -join ((1..$n) | ForEach-Object { "{0:x2}" -f (Get-Random -Maximum 256) }) }

# ---- the victim engine
function V([string[]]$a) {
    if ($Victim -eq "py") { $o = Remote ("python3 -I $R/cli/bcnp2p.py -d $W/v " + ($a -join " ")) }
    else {
        $out = "$Data\out.txt"
        Start-Process -FilePath $Exe -ArgumentList (@("--data", "`"$Data\v`"", "--engine") + ($a | ForEach-Object { "`"$_`"" })) -Wait -NoNewWindow -RedirectStandardOutput $out | Out-Null
        $o = (Get-Content $out -Raw -Encoding UTF8); if ($o -eq $null) { $o = "" }
    }
    foreach ($l in ($o -split "`r?`n")) { if ($l) { Write-Host "     victim> $l" } }
    $o
}
function PutTrade($t) {
    $j = $t | ConvertTo-Json -Depth 8 -Compress
    if ($Victim -eq "py") { Remote "mkdir -p $W/v/trades; echo $([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($j))) | base64 -d > $W/v/trades/$($t.key).json" | Out-Null }
    else { New-Item -ItemType Directory -Force "$Data\v\trades" | Out-Null; [IO.File]::WriteAllText("$Data\v\trades\$($t.key).json", $j, (New-Object Text.UTF8Encoding $false)) }
}
function GetTrade([string]$key) {
    $j = if ($Victim -eq "py") { Remote "cat $W/v/trades/$key.json" } else { Get-Content "$Data\v\trades\$key.json" -Raw -Encoding UTF8 }
    try { $j | ConvertFrom-Json } catch { $null }
}

Write-Host "=== 0. relay on 166, victim engine: $Victim"
Remote "python3 -I $R/cli/mh.py $R/bin2 $W stopall; rm -rf $W; mkdir -p $W" | Out-Null
Write-Host "   " (Remote "python3 -I $R/cli/mh.py $R/bin2 $W relay-start 7447")
Remove-Item -Recurse -Force $Data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $Data | Out-Null
if ($Victim -eq "py") {
    Remote "echo '[]' > $W/arbiters.json" | Out-Null
    V @("init", "--name", "v", "--relay", $Relay, "--walletd", "http://127.0.0.1:9", "--node", "127.0.0.1:9081", "--bin", "$R/bin2", "--arbiters", "$W/arbiters.json") | Out-Null
} else {
    "[]" | Set-Content "$Data\arbiters.json"
    V @("setup", $Relay, "127.0.0.1:9081", "http://127.0.0.1:9", "$PSScriptRoot\node", "$Data\arbiters.json") | Out-Null
}
$me = (((V @("whoami")) -split "`r?`n") | Where-Object { $_ -match '^\{' } | Select-Object -Last 1) | ConvertFrom-Json
Check ($me.nostr.Length -eq 64) "victim identity $($me.nostr.Substring(0, 12))…"

# ---- 1. trade messages: one trade per scenario, all delivered, then one sync
$P = Key; $A = Key; $X = Key     # counterparty, arbitrator, outsider
$arb = @{ name = "arbT"; nostr = $A.pk; escrow = "00" }
$sc = @(
    # name, side, state, from (P/A/X/spoof), message, expected state ("*" = any; the point is that the rest goes on)
    @{ n = "a message with a missing field does not stop the others"; side = "seller"; st = "LOCKED"; from = "P"; t = "paid"; raw = $true; exp = "*" },
    @{ n = "arbitrator cannot overwrite a key share the buyer holds"; side = "buyer"; st = "FUNDED"; from = "A"; t = "arb_share"; pair = "BA"; exp = "FUNDED"; keepBA = $true },
    @{ n = "a 'dispute' that comes early is kept, not lost"; side = "seller"; st = "KEYS"; from = "P"; t = "dispute"; exp = "KEYS"; deferred = $true },
    @{ n = "outsider chat is not shown as the counterparty's"; side = "seller"; st = "LOCKED"; from = "X"; chat = "pay to bc1qEVIL instead"; exp = "LOCKED" },
    @{ n = "counterparty chat is shown (control)"; side = "seller"; st = "LOCKED"; from = "P"; chat = "hello from the buyer"; exp = "LOCKED" },
    @{ n = "spoofed author (seal by outsider, rumor names the buyer): 'paid' ignored"; side = "seller"; st = "LOCKED"; from = "spoof"; t = "paid"; exp = "LOCKED" },
    @{ n = "arbitrator cannot report the buyer's payment"; side = "seller"; st = "LOCKED"; from = "A"; t = "paid"; exp = "LOCKED" },
    @{ n = "'paid' for another trade id is ignored (replay)"; side = "seller"; st = "LOCKED"; from = "P"; t = "paid"; other = $true; exp = "LOCKED" },
    @{ n = "'paid' before the deposit is ignored"; side = "seller"; st = "READY"; from = "P"; t = "paid"; exp = "READY" },
    @{ n = "'paid' cannot take back a claimable trade"; side = "seller"; st = "CLAIMABLE"; from = "P"; t = "paid"; exp = "CLAIMABLE" },
    @{ n = "'dispute' cannot block a claimable trade"; side = "seller"; st = "CLAIMABLE"; from = "P"; t = "dispute"; exp = "CLAIMABLE" },
    @{ n = "'claimed' during a dispute does not close it (the arbitrator's share must still arrive)"; side = "buyer"; st = "DISPUTE"; from = "P"; t = "claimed"; exp = "DISPUTE" },
    @{ n = "'resolved' cannot take a claimable trade"; side = "buyer"; st = "CLAIMABLE"; from = "A"; t = "resolved"; exp = "CLAIMABLE" },
    @{ n = "'paid' from the buyer in LOCKED moves on (control)"; side = "seller"; st = "LOCKED"; from = "P"; t = "paid"; exp = "PAID" },
    @{ n = "'claimed' after release closes the trade (control)"; side = "seller"; st = "RELEASED"; from = "P"; t = "claimed"; exp = "CLOSED" },
    @{ n = "'resolved' in a dispute: lost (control)"; side = "buyer"; st = "DISPUTE"; from = "A"; t = "resolved"; exp = "LOST" }
)
Write-Host "=== 1. $($sc.Count) trades, one forged or out-of-place message each"
foreach ($s in $sc) {
    $tk = Key
    $s.key = Hex 16; $s.tid = Hex 32
    PutTrade ([ordered]@{ key = $s.key; offer_id = $s.key; trade_id = $s.tid; role = "maker"; side = $s.side; proto = "escrow"; pv = 2
        amount = "100"; coin = "BTC"; total = "0.001"; state = $s.st; nostr_sk = $tk.sk; peer_pk = $P.pk; arb = $arb
        sH = ("ab" * 32); shares = @{ SB = @{ share = ("11" * 32) }; BA = @{ share = ("22" * 32) } }
        created = [int][double]::Parse((Get-Date -UFormat %s)); chat = @(); log = @() })
    $fromSk = @{ P = $P.sk; A = $A.sk; X = $X.sk; spoof = $X.sk }[$s.from]
    if ($s.chat) { $res = Forge @("send", $Relay, $fromSk, $tk.pk, $s.chat, "14") }
    else {
        $msg = @{ t = $s.t; offer = $s.key; trade = $(if ($s.other) { Hex 32 } else { $s.tid }); xtxid = "forged-tx"; txid = "forged"; reason = "forged"; side = "seller"; note = "forged"; winner = "seller" }
        if ($s.raw) { $msg = @{ t = $s.t; offer = $s.key; trade = $s.tid } }       # no xtxid
        if ($s.pair) { $msg.pair = $s.pair; $msg.share = ("33" * 32) }
        $msg = $msg | ConvertTo-Json -Compress
        $res = if ($s.from -eq "spoof") { Forge @("spoof", $Relay, $X.sk, $P.pk, $tk.pk, $msg) } else { Forge @("send", $Relay, $fromSk, $tk.pk, $msg) }
    }
    if ($res -notmatch "sent") { Check $false "deliver: $res" }
}
V @("sync") | Out-Null
foreach ($s in $sc) {
    $t = GetTrade $s.key
    $st = if ($t) { $t.state } else { "?" }
    if ($s.chat) {
        $texts = @($t.chat | ForEach-Object { $_.text })
        $shown = $texts -contains $s.chat
        Check ($(if ($s.from -eq "P") { $shown } else { -not $shown })) "$($s.n) (chat: $(if ($shown) { 'shown' } else { 'not shown' }))"
    } elseif ($s.keepBA) { Check ($st -eq $s.exp -and $t.shares.BA.share -eq ("22" * 32)) "$($s.n): BA share kept, $($s.st) -> $st" }
    elseif ($s.deferred) { Check ($st -eq $s.exp -and @($t.deferred | Where-Object { $_ }).Count -eq 1) "$($s.n): $($s.st) -> $st, deferred $(@($t.deferred | Where-Object { $_ }).Count)" }
    else { Check ($s.exp -eq "*" -or $st -eq $s.exp) "$($s.n): $($s.st) -> $st" }
}

# the early 'dispute' applies once the trade gets to a state where it means something
$d = $sc | Where-Object { $_.deferred } | Select-Object -First 1
$t = GetTrade $d.key; $t.state = "LOCKED"
$h = @{}; foreach ($p in $t.PSObject.Properties) { $h[$p.Name] = $p.Value }; PutTrade $h
V @("sync") | Out-Null
$t = GetTrade $d.key
Check ($t.state -eq "DISPUTE" -and @($t.deferred | Where-Object { $_ }).Count -eq 0) "the kept 'dispute' applies after the trade reaches LOCKED: $($t.state)"

# a take with a broken escrow key does not mark the offer taken
$mk = Key; $okey = Hex 16
PutTrade ([ordered]@{ key = $okey; offer_id = $okey; role = "maker"; side = "seller"; proto = "escrow"; pv = 2; amount = "100"; coin = "BTC"; total = "0.001"
    state = "OFFER"; nostr_sk = $mk.sk; nonce_m = (Hex 32); esc_sk = ("01" * 32); offer_tags = @(); created = 0; chat = @(); log = @() })
$take = @{ t = "take"; offer = $okey; nonce_t = (Hex 32); esc_pub = "zz"; proto = "escrow"; pv = 2 } | ConvertTo-Json -Compress
Forge @("send", $Relay, $X.sk, $mk.pk, $take) | Out-Null
V @("sync") | Out-Null
$t = GetTrade $okey
Check ($t.state -eq "OFFER" -and -not $t.peer_pk) "a malformed take is ignored, the offer stays open: $($t.state)"

# ---- 2. the arbitrator: a party cannot pose as the other side
Write-Host "=== 2. victim is the arbitrator; the seller poses as the buyer"
$arbList = "[{`"name`":`"victim`",`"nostr`":`"$($me.nostr)`",`"escrow`":`"$($me.escrow)`"}]"
if ($Victim -eq "py") { Remote "echo $([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($arbList))) | base64 -d > $W/arbiters.json" | Out-Null } else { [IO.File]::WriteAllText("$Data\arbiters.json", $arbList) }
$S1 = Key; $B1 = Key; $se = (Forge @("esckeys", "$R/bin2")) | ConvertFrom-Json; $be = (Forge @("esckeys", "$R/bin2")) | ConvertFrom-Json
$offer = Hex 16; $nm = Hex 32; $nt = Hex 32; $tid = (Forge @("tid", $offer, $nm, $nt)).Trim()
foreach ($p in @(@($S1, "seller"), @($B1, "buyer"))) {
    $m = @{ t = "arb_setup"; offer = $offer; trade = $tid; nonce_m = $nm; nonce_t = $nt; proto = "escrow"; pv = 2; seller_esc = $se.public; buyer_esc = $be.public
        amount = "100"; coin = "BTC"; side = $p[1] } | ConvertTo-Json -Compress
    Forge @("send", $Relay, $p[0].sk, $me.nostr, $m) | Out-Null
}
V @("sync") | Out-Null
# the seller now files a dispute claiming to be the buyer
$m = @{ t = "dispute"; offer = $offer; trade = $tid; side = "buyer"; reason = "I paid, seller silent (forged: sent by the seller)"; xtxid = "x" } | ConvertTo-Json -Compress
Forge @("send", $Relay, $S1.sk, $me.nostr, $m) | Out-Null
V @("sync") | Out-Null
$t = GetTrade $tid
Check ($t -ne $null -and @($t.parties).Count -eq 2) "arbitrator registered both parties"
$bs = if ($t -and $t.by_side) { $t.by_side } else { $null }
Check ($bs -eq $null -or $bs.buyer -ne $S1.pk) "a dispute from the seller is not recorded as the buyer's (by_side.buyer: $(if ($bs -and $bs.buyer) { $bs.buyer.Substring(0, 8) } else { '-' }), seller key $($S1.pk.Substring(0, 8)))"
Check ($t -ne $null -and $t.state -eq "DISPUTE") "the dispute itself is recorded"

Remote "python3 -I $R/cli/mh.py $R/bin2 $W stopall" | Out-Null
Write-Host ("=== RESULT ($Victim): " + $(if ($script:ok) { "ALL OK" } else { "SOME CHECKS FAILED" }))
