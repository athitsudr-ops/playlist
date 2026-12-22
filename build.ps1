# Builds Playlist.exe with the C# compiler that ships with Windows. No SDK needed.
param([string]$Out = "$PSScriptRoot\Playlist.exe")
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$ico = "$root\src\app.ico"

if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $s = 64
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $fill = { param($c, $x, $y, $w, $h) $b = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($c)); $g.FillRectangle($b, $x, $y, $w, $h); $b.Dispose() }
    & $fill '#FFFFFF' 10 2 44 60
    & $fill '#000000' 15 8 34 26
    & $fill '#FFFFFF' 20 12 24 18
    & $fill '#000000' 15 44 15 5
    & $fill '#000000' 20 39 5 15
    $b = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#000000'))
    $g.FillEllipse($b, 34, 46, 8, 8); $g.FillEllipse($b, 43, 40, 8, 8)
    $g.Dispose()
    # 32-bit BMP icon entry: header, bottom-up BGRA pixels, empty AND mask
    $ms = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $ms
    $size = 40 + $s * $s * 4 + $s * 8
    0, 1, 1 | ForEach-Object { $w.Write([uint16]$_) }
    $w.Write([byte]$s); $w.Write([byte]$s); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$size); $w.Write([uint32]22)
    $w.Write([uint32]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([uint16]1); $w.Write([uint16]32)
    0, 0, 0, 0, 0, 0 | ForEach-Object { $w.Write([uint32]$_) }
    for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) { $w.Write([int]$bmp.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ($s * 8)))
    [IO.File]::WriteAllBytes($ico, $ms.ToArray())
    $bmp.Dispose()
}

# The glass shader, compiled with the Direct3D compiler that ships with Windows
Add-Type -Namespace Native -Name D3D -MemberDefinition @"
[DllImport("d3dcompiler_47.dll")] public static extern int D3DCompile(byte[] src, IntPtr size, string name, IntPtr defs, IntPtr inc, string entry, string target, uint f1, uint f2, out IntPtr code, out IntPtr errors);
[UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate IntPtr Getter(IntPtr self);
public static byte[] Bytes(IntPtr blob) {
    IntPtr table = Marshal.ReadIntPtr(blob);
    var ptr = (Getter)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 3 * IntPtr.Size), typeof(Getter));
    var len = (Getter)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 4 * IntPtr.Size), typeof(Getter));
    var data = new byte[(int)len(blob)]; Marshal.Copy(ptr(blob), data, 0, data.Length); return data;
}
"@
$shaders = @(); $shaderArgs = @()
foreach ($name in 'LiquidGlass', 'LiquidBackdrop') {
$hlsl = [IO.File]::ReadAllBytes("$root\src\$name.hlsl")
$code = [IntPtr]::Zero; $errors = [IntPtr]::Zero
$hr = [Native.D3D]::D3DCompile($hlsl, [IntPtr]$hlsl.Length, "$name.hlsl", [IntPtr]::Zero, [IntPtr]::Zero, "main", "ps_3_0", 0, 0, [ref]$code, [ref]$errors)
if ($hr -ne 0) { throw "Shader failed: $(if ($errors -ne [IntPtr]::Zero) { [Text.Encoding]::ASCII.GetString([Native.D3D]::Bytes($errors)) })" }
$shader = Join-Path $env:TEMP "$name.$PID.ps"
[IO.File]::WriteAllBytes($shader, [Native.D3D]::Bytes($code))
$shaders += $shader; $shaderArgs += "/resource:$shader,$name.ps"
}

# Fonts go in as WPF resources, so the program stays a single file
$fonts = Join-Path $env:TEMP "EmuLauncher.$PID.g.resources"
$rw = New-Object Resources.ResourceWriter $fonts
Get-ChildItem "$root\src\fonts\*.ttf" | ForEach-Object {
    $rw.AddResource("fonts/$($_.Name.ToLowerInvariant())", [IO.Stream](New-Object IO.MemoryStream (,[IO.File]::ReadAllBytes($_.FullName))))
}
$rw.Close()

$refs = 'System.dll', 'System.Core.dll', 'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll',
        'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll' | ForEach-Object { "/r:$fw\$_" }
# compiled under its internal name, which the built-in fonts are looked up by
$made = Join-Path $env:TEMP "playlist-build.$PID"
New-Item -ItemType Directory -Force $made | Out-Null
$src = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }

& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$made\EmuLauncher.exe" "/win32icon:$ico" `
    "/resource:$root\src\MainWindow.xaml,MainWindow.xaml" "/resource:$root\src\pads.txt,pads.txt" $shaderArgs "/resource:$fonts,EmuLauncher.g.resources" $refs $src
$ok = $LASTEXITCODE; Remove-Item ($shaders + $fonts)
if ($ok -ne 0) { throw "Build failed ($ok)" }
Copy-Item "$made\EmuLauncher.exe" $Out -Force
Remove-Item $made -Recurse -Force
"Built $Out"
