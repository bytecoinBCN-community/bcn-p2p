# A computer that was off for days: a message whose gift wrap carries a time 3.5 days ago (NIP-59 allows up to 2 days
# before sending) must still be found. The message is put on the stand relay from the VPS. TEST ONLY.
param([string]$Exe = "$PSScriptRoot\dist\BCNP2P.exe", [string]$Vps = $env:BCNP2P_STAND_SSH, [string]$Key = $env:BCNP2P_STAND_KEY)
$ErrorActionPreference = "Stop"; $script:good = $true
function Check($c, $w) { Write-Host ("   [{0}] {1}" -f $(if ($c) { "ok" } else { "FAIL" }), $w); if (-not $c) { $script:good = $false } }
$d = "$env:TEMP\bcnp2p-offline"; $vd = "/tmp/bcnp2p-offline"
$tsk = -join ((1..32) | ForEach-Object { "{0:x2}" -f (Get-Random -Max 256) }); $psk = -join ((1..32) | ForEach-Object { "{0:x2}" -f (Get-Random -Max 256) })
$text = "offline test $(Get-Random)"
& ssh -n -o BatchMode=yes -i $Key $Vps "rm -rf $vd; mkdir $vd; cp /opt/bcn-p2p-test/nostr.py $vd/"
$py = @"
import sys, time; sys.path.insert(0, '$vd'); import nostr
now = int(time.time()); nostr._past = lambda: now - int(3.5 * 86400)
tpk, ppk = nostr.pubkey('$tsk'), nostr.pubkey('$psk')
ev = nostr.gift_wrap('$psk', tpk, 14, '$text', tags=[['p', tpk]])
print(ppk, ev['created_at'] - now, 'published' if nostr.publish(['ws://127.0.0.1:7447'], ev) else 'refused')
"@
$r = ($py | & ssh -T -o BatchMode=yes -i $Key $Vps "sed '1s/^\xEF\xBB\xBF//' | tr -d '\r' | python3 -I -; rm -rf $vd") -split " "
Check ($r[2] -eq "published") "a wrap dated $([math]::Round([int]$r[1] / 86400, 1)) days back is on the relay"
if (Test-Path $d) { Remove-Item -Recurse -Force $d }; New-Item -ItemType Directory "$d\trades" | Out-Null
[IO.File]::WriteAllText("$d\settings.json", "{`"nostr_sk`":`"$("04" * 32)`",`"net`":`"test`",`"language`":`"en`",`"relays`":[`"wss://p2p-test.bytecoin.community/relay`"],`"node`":`"127.0.0.1:9`",`"walletd`":`"http://127.0.0.1:9`",`"market`":false,`"bin`":`"$($PSScriptRoot.Replace('\','/'))/node`"}")
$k = "ce" * 16; $made = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - 4 * 86400
[IO.File]::WriteAllText("$d\trades\$k.json", "{`"key`":`"$k`",`"offer_id`":`"$k`",`"role`":`"maker`",`"side`":`"seller`",`"state`":`"PAID`",`"amount`":`"1000`",`"coin`":`"BTC`",`"total`":`"0.01`",`"address`":`"bcnZescrow`",`"proto`":`"escrow`",`"pv`":2,`"nostr_sk`":`"$tsk`",`"peer_pk`":`"$($r[0])`",`"trade_id`":`"$("6" * 64)`",`"created`":$made}")
Start-Process $Exe -ArgumentList "--data `"$d`" --engine sync" -Wait -NoNewWindow -RedirectStandardOutput "$d\o.txt"
$t = Get-Content "$d\trades\$k.json" -Raw | ConvertFrom-Json
Check (@($t.chat | Where-Object { $_.text -eq $text }).Count -eq 1) "a trade begun 4 days ago gets the message ($(Split-Path -Leaf (Split-Path $Exe)))"
Remove-Item -Recurse -Force $d
Write-Host ("=== RESULT: " + $(if ($script:good) { "ALL OK" } else { "SOME CHECKS FAILED" }))
