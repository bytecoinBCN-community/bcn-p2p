# Builds dist\BCNP2P.exe with the C# compiler that ships with Windows (.NET Framework 4.8). TEST VERSION.
# Put walletd.exe + bcn-escrow.exe (escrow build, ..\walletd-escrow\Dockerfile.win) into .\node to bundle them.
# -Main: the main-network build (dist-main): no test network, test wallet or faucet; main-arbiters.json embedded.
param([switch]$Main)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$refs = @('System.dll', 'System.Core.dll', 'System.Xaml.dll', 'System.Xml.dll', 'System.Numerics.dll', 'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll',
          'WPF\PresentationFramework.dll', 'System.Web.Extensions.dll', 'System.Management.dll') | ForEach-Object { '/r:' + (Join-Path $fw $_) }
$obj = Join-Path $root 'obj'; $dist = Join-Path $root $(if ($Main) { 'dist-main' } else { 'dist' })
New-Item -ItemType Directory -Force $obj, $dist, (Join-Path $root 'assets') | Out-Null

$ico = Join-Path $root 'assets\app.ico'
if (-not (Test-Path $ico)) {
    $drefs = $refs + @('/r:' + (Join-Path $fw 'System.Drawing.dll'))
    & $csc /nologo /target:exe /out:"$obj\MakeIcon.exe" $drefs (Join-Path $root 'tools\MakeIcon.cs')
    if ($LASTEXITCODE -ne 0) { throw 'MakeIcon build failed' }
    & "$obj\MakeIcon.exe" $ico (Join-Path $root 'assets\icon-256.png')
}

$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$langs = Get-ChildItem (Join-Path $root 'src\lang') -Filter *.txt | ForEach-Object { "/resource:$($_.FullName),BcnP2P.lang.$($_.Name)" }
$flavor = if ($Main) { @('/define:MAINNET', "/resource:$root\src\main-arbiters.json,BcnP2P.main-arbiters.json") } else { @("/resource:$root\src\stand-arbiters.json,BcnP2P.stand-arbiters.json") }
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /utf8output /codepage:65001 `
    /out:"$dist\BCNP2P.exe" /win32icon:"$ico" /win32manifest:"$root\src\app.manifest" `
    /resource:"$root\src\Styles.xaml,BcnP2P.Styles.xaml" $flavor $langs $refs $src
if ($LASTEXITCODE -ne 0) { throw 'BCNP2P build failed' }
$node = Join-Path $root 'node'
if (Test-Path (Join-Path $node 'bcn-escrow.exe')) {
    New-Item -ItemType Directory -Force (Join-Path $dist 'node') | Out-Null
    Copy-Item (Join-Path $node '*') (Join-Path $dist 'node') -Force
}
Write-Host "OK: $dist\BCNP2P.exe"
