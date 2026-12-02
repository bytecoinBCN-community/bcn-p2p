# Portable TEST PREVIEW archive: release\BCNP2P-<version>-win-portable.zip + SHA256SUMS.txt. Testnet only, unsigned.
# -Main: the public main-network archive for GitHub: release\github\BCNP2P-<x.y.z>-win-portable.zip + SHA256SUMS,
#        README in the 8 languages of bytecoin.community (portable\main\README*.txt).
param([switch]$Main)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& (Join-Path $root 'build.ps1') -Main:$Main
$ver = [regex]::Matches([IO.File]::ReadAllText("$root\src\App.cs"), 'Version = "([^"]+)"') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $_ -match $(if ($Main) { '-main$' } else { '-test$' }) } | Select-Object -First 1
$name = "BCNP2P-" + $(if ($Main) { $ver -replace '-main$', '' } else { $ver }) + "-win-portable"; $rel = Join-Path $root $(if ($Main) { 'release\github' } else { 'release' }); $d = Join-Path $rel $name
New-Item -ItemType Directory -Force $rel | Out-Null
if (Test-Path $d) { Remove-Item -Recurse -Force $d }
foreach ($x in 'node', 'data', 'licenses', 'source-patches') { New-Item -ItemType Directory -Force (Join-Path $d $x) | Out-Null }
Copy-Item "$root\$(if ($Main) { 'dist-main' } else { 'dist' })\BCNP2P.exe" $d
Copy-Item "$root\node\walletd.exe", "$root\node\bcn-escrow.exe" "$d\node"
if ($Main) { foreach ($f in Get-ChildItem "$root\portable\main" -Filter "README*.txt") { [IO.File]::WriteAllText("$d\$($f.Name)", ([IO.File]::ReadAllText($f.FullName) -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding $true)) } }
else { Copy-Item "$root\portable\README.txt" "$d\README.txt" }
[IO.File]::WriteAllText("$d\data\portable.txt", "This folder makes the app portable: settings, keys, trades$(if (-not $Main) { ' and the test wallet' }) are kept here.`r`n")
Copy-Item "$root\..\..\bcn-wallet-gui\LICENSE", "$root\..\..\bcn-wallet-gui\COPYING" "$d\licenses"
Copy-Item "$root\..\walletd-escrow\*.patch", "$root\..\walletd-escrow\Dockerfile.win", "$root\..\walletd-escrow\README.md" "$d\source-patches"
# -Main: atomic swaps in the same archive: the BasicSwap package of basicswap-bcn/winpkg (unpacked into basicswap-pkg\
# from BasicSwap-BCN-<ver>-win64.zip); the app sets it up and starts it (src\BsxLocal.cs). Data stays in %LOCALAPPDATA%.
if ($Main) {
    $bsx = Get-ChildItem "$root\basicswap-pkg" -Directory -Filter "BasicSwap-BCN-*-win64" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $bsx) { throw "basicswap-pkg\BasicSwap-BCN-*-win64 missing: unpack the package built by basicswap-bcn\winpkg\build-pkg.ps1" }
    & robocopy $bsx.FullName "$d\basicswap" /E /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { throw "copy of BasicSwap failed" }
    if (Get-ChildItem "$d\basicswap" -Recurse -File | Where-Object { $_.Name -match '^basicswap\.json$|\.wallet$|^wallet\.dat$|\.log$' }) { throw "data files in the BasicSwap package" }
}
$bad = Get-ChildItem $d -Recurse -File | Where-Object { $_.FullName -notlike "$d\basicswap\*" -and $_.Name -match 'settings\.json|\.wallet|mnemonic|seen\.json' }
if ($bad) { throw "private files in the package: $($bad.FullName)" }
$zip = "$rel\$name.zip"; if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::Open($zip, 'Create')   # entry by entry: .NET 4.x CreateFromDirectory may write backslashes
try { foreach ($f in Get-ChildItem $d -Recurse -File) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f.FullName, ($name + '/' + $f.FullName.Substring($d.Length + 1).Replace('\', '/')), 'Optimal') } } finally { $z.Dispose() }
$sum = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText("$rel\$(if ($Main) { 'SHA256SUMS' } else { 'SHA256SUMS.txt' })", "$sum  $name.zip`n")
Remove-Item -Recurse -Force $d
Write-Host "$zip $([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB $sum"
