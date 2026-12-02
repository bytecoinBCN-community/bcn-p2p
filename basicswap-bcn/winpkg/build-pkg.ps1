# Builds the portable Windows package "BasicSwap with Bytecoin (BCN)". bcn-p2p, TEST VERSION.
# Runs on Windows x64 that already has (all checked in the 02.12.2026 VM run, see ../README.md "Native Windows"):
#   -Python   a python.org Python 3.13 install (copied whole, it is relocatable)
#   -SitePkgs site-packages of a venv where BasicSwap 0.19.2's requirements are installed, including the coincurve
#             wheel built for it (../win-build) and certifi; the basicswap package itself is taken from -Src
#   -Src      a BasicSwap 0.19.2 checkout (gets the BCN module, rate precision and the Windows fixes here)
#   -Gpg      a GnuPG for Windows install (gnupg.org gnupg-w32), copied in portable mode
#   -BcnZip   bytecoin-3.5.1-p2-win64.zip (or -p3; sha256 checked against the pin in basicswap/interface/bcn/core.py,
#             and env.cmd's BCN_VERSION_TAG must name the same release)
# Writes <Out>\BasicSwap-BCN-<Version>-win64\ and <Out>\BasicSwap-BCN-<Version>-win64.zip + .sha256.
param(
    [string]$Python = "C:\bsx\python",
    [string]$SitePkgs = "C:\bsx\venv\Lib\site-packages",
    [string]$Src = "C:\bsx\basicswap",
    [string]$Gpg = "C:\Program Files\GnuPG",
    [string]$BcnZip = "C:\pkgbuild\in\bytecoin-3.5.1-p2-win64.zip",
    [string]$Module = "C:\pkgbuild\in\basicswap-bcn",
    [string]$Out = "C:\pkgbuild\out",
    [string]$Version = "0.1.0"
)
$ErrorActionPreference = "Stop"
function Robo($from, $to, [string[]]$more) {
    & robocopy $from $to /E /NFL /NDL /NJH /NJS /NP @more | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $from -> $to failed ($LASTEXITCODE)" }
}
$name = "BasicSwap-BCN-$Version-win64"
$pkg = Join-Path $Out $name
$work = Join-Path $Out "src"
Remove-Item -Recurse -Force $pkg, $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $pkg, $work | Out-Null

# 0. the BCN release: hash must match the pin
$zn = [regex]::Escape((Split-Path $BcnZip -Leaf))
$pin = (Select-String -Path "$Module\basicswap\interface\bcn\core.py" -Pattern ("`"" + $zn + "`": `"([0-9a-f]{64})`"")).Matches[0].Groups[1].Value
if ((Get-Content "$PSScriptRoot\files\env.cmd" -Raw) -notmatch [regex]::Escape("BCN_VERSION_TAG=" + ((Split-Path $BcnZip -Leaf) -replace '^bytecoin-3\.5\.1|-win64\.zip$', ''))) { throw "env.cmd BCN_VERSION_TAG does not match $BcnZip" }
$h = (Get-FileHash $BcnZip -Algorithm SHA256).Hash.ToLower()
if ($h -ne $pin) { throw "bytecoin zip sha256 $h does not match the pin $pin" }

# 1. BasicSwap source + BCN module (copy of the checkout, so the original is left alone)
Robo $Src $work @("/XD", ".git", "__pycache__", "/XF", "*.pyc")
& "$Python\python.exe" -I "$Module\register_bcn.py" $work; if ($LASTEXITCODE) { throw "register_bcn failed" }
& "$Python\python.exe" -I "$Module\windows_compat.py" $work; if ($LASTEXITCODE) { throw "windows_compat failed" }

# 2. Python (without tests, IDLE, Tk and docs) + the requirements + basicswap
Robo $Python "$pkg\python" @("/XD", "test", "idlelib", "tkinter", "tcl", "Doc", "Tools", "turtledemo", "__pycache__", "/XF", "*.pyc")
Robo $SitePkgs "$pkg\python\Lib\site-packages" @("/XD", "basicswap", "basicswap-*", "__pycache__", "/XF", "*.pyc", "__editable__*", "basicswap*.pth")
Get-ChildItem "$pkg\python\Lib\site-packages" -Directory -Filter "basicswap-*.dist-info" | Remove-Item -Recurse -Force
Robo "$work\basicswap" "$pkg\python\Lib\site-packages\basicswap" @("/XD", "__pycache__", "/XF", "*.pyc")

# 3. GnuPG, portable: an empty gpgconf.ctl next to gpgconf.exe makes it use <pkg>\gnupg\home, not the registry
Robo $Gpg "$pkg\gnupg"
Set-Content "$pkg\gnupg\bin\gpgconf.ctl" "" -Encoding ascii

# 4. BCN release, scripts, README, licences
New-Item -ItemType Directory -Force "$pkg\bcn" | Out-Null
Copy-Item $BcnZip "$pkg\bcn\"
Copy-Item "$PSScriptRoot\files\*" $pkg
Copy-Item "$work\LICENSE" "$pkg\LICENSE-BasicSwap.txt" -ErrorAction SilentlyContinue

# 5. check: the packaged Python runs BasicSwap with the BCN module, without the venv
$env:PYTHONNOUSERSITE = "1"
$v = & "$pkg\python\python.exe" -I -c "import basicswap, basicswap.interface.bcn.bcn as b, coincurve, certifi, gnupg; print(basicswap.__version__)"
if ($LASTEXITCODE) { throw "packaged python cannot import basicswap" }
$g = & "$pkg\gnupg\bin\gpg.exe" --version | Select-Object -First 1

# 6. zip + sha256
$zip = Join-Path $Out "$name.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path $pkg -DestinationPath $zip -CompressionLevel Optimal
$zh = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
"$zh  $name.zip" | Set-Content "$zip.sha256" -Encoding ascii
"basicswap $v, $g, $(Split-Path $BcnZip -Leaf) $($h.Substring(0,12))..."
"package: $zip"
"size MB: {0:N1}" -f ((Get-Item $zip).Length / 1MB)
"sha256: $zh"
