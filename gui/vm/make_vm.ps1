# TEST ONLY. Creates the Hyper-V VM "BCNP2P-PCUT" (Windows 11 LTSC evaluation, unattended) for the power cut test.
# Needs: the user in "Hyper-V Administrators", C:\VMs\win11-ltsc-eval.iso, C:\VMs\win\tester-password.txt.
param([string]$Name = "BCNP2P-PCUT", [string]$Iso = "C:\VMs\win11-ltsc-eval.iso", [string]$Dir = "C:\VMs\win")
$ErrorActionPreference = "Stop"
$pw = (Get-Content "$Dir\tester-password.txt" -Raw).Trim()
New-Item -ItemType Directory -Force "$Dir\unattend" | Out-Null
$x = [IO.File]::ReadAllText("$PSScriptRoot\autounattend.template.xml").Replace("__PASSWORD__", [Security.SecurityElement]::Escape($pw))
[IO.File]::WriteAllText("$Dir\unattend\autounattend.xml", $x, (New-Object Text.UTF8Encoding $false))

# a small ISO with autounattend.xml (Windows Setup looks for it on every drive), made with IMAPI2 (built into Windows)
$img = New-Object -ComObject IMAPI2FS.MsftFileSystemImage
$img.FileSystemsToCreate = 3; $img.VolumeName = "UNATTEND"
$img.Root.AddTree("$Dir\unattend", $false)
$stream = $img.CreateResultImage().ImageStream
Add-Type -TypeDefinition @"
using System; using System.IO; using System.Runtime.InteropServices; using System.Runtime.InteropServices.ComTypes;
public static class IsoWriter { public static void Save(object s, string path) { var st = (IStream)s; using (var f = File.Create(path)) { var buf = new byte[65536]; var p = Marshal.AllocCoTaskMem(4); try { while (true) { st.Read(buf, buf.Length, p); int n = Marshal.ReadInt32(p); if (n <= 0) break; f.Write(buf, 0, n); } } finally { Marshal.FreeCoTaskMem(p); } } } }
"@
[IsoWriter]::Save($stream, "$Dir\unattend.iso")

if (Get-VM $Name -ErrorAction SilentlyContinue) { throw "VM $Name exists already" }
$vhd = "$Dir\$Name.vhdx"
New-VHD -Path $vhd -SizeBytes 60GB -Dynamic | Out-Null
New-VM -Name $Name -Generation 2 -MemoryStartupBytes 4GB -VHDPath $vhd -SwitchName "Default Switch" | Out-Null
Set-VM $Name -ProcessorCount 2 -StaticMemory -AutomaticCheckpointsEnabled $false -CheckpointType Disabled
Add-VMDvdDrive $Name -Path $Iso
Add-VMDvdDrive $Name -Path "$Dir\unattend.iso"
$dvd = (Get-VMDvdDrive $Name | Where-Object Path -eq $Iso)
Set-VMFirmware $Name -FirstBootDevice $dvd -SecureBootTemplate MicrosoftWindows
Start-VM $Name
# "Press any key to boot from CD or DVD": answer it for the first 8 seconds only (later Enters reached Setup and pressed Cancel)
$kb = Get-CimInstance -Namespace root\virtualization\v2 -ClassName Msvm_Keyboard | Where-Object { $_.SystemName -eq (Get-VM $Name).Id.Guid.ToUpper() -or $_.SystemName -eq (Get-VM $Name).Id.Guid }
for ($i = 0; $i -lt 8; $i++) { if ($kb) { try { Invoke-CimMethod -InputObject $kb -MethodName TypeKey -Arguments @{ keyCode = 13 } | Out-Null } catch { } }; Start-Sleep 1 }
Write-Host "VM $Name started; Windows installs by itself (about 30-60 min). Keyboard found: $([bool]$kb)"
