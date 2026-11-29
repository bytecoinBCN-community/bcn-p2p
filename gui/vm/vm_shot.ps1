# TEST ONLY. Saves a picture of a Hyper-V VM's screen (the thumbnail Hyper-V Manager shows), as PNG.
param([string]$Name = "BCNP2P-PCUT", [string]$Out = "$env:TEMP\vm-screen.png", [int]$W = 1024, [int]$H = 768)
Add-Type -AssemblyName System.Drawing
$svc = Get-CimInstance -Namespace root\virtualization\v2 -ClassName Msvm_VirtualSystemManagementService
$vm = Get-CimInstance -Namespace root\virtualization\v2 -ClassName Msvm_ComputerSystem -Filter "ElementName='$Name'"
$set = Get-CimAssociatedInstance -InputObject $vm -ResultClassName Msvm_VirtualSystemSettingData | Where-Object { $_.VirtualSystemType -eq "Microsoft:Hyper-V:System:Realized" }
$r = Invoke-CimMethod -InputObject $svc -MethodName GetVirtualSystemThumbnailImage -Arguments @{ TargetSystem = $set; WidthPixels = [uint16]$W; HeightPixels = [uint16]$H }
$px = $r.ImageData
$bmp = New-Object Drawing.Bitmap $W, $H, ([Drawing.Imaging.PixelFormat]::Format16bppRgb565)
$data = $bmp.LockBits((New-Object Drawing.Rectangle 0, 0, $W, $H), [Drawing.Imaging.ImageLockMode]::WriteOnly, $bmp.PixelFormat)
$n = [Math]::Min($px.Length, $data.Stride * $H)
if ($n -gt 0) { [Runtime.InteropServices.Marshal]::Copy([byte[]]$px, 0, $data.Scan0, $n) }; $bmp.UnlockBits($data)
"image bytes: $($px.Length), return $($r.ReturnValue)"
$bmp.Save($Out, [Drawing.Imaging.ImageFormat]::Png); $Out
