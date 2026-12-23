# Builds Playlist.exe with the C# compiler that ships with Windows. No SDK needed.
param([string]$Out = "$PSScriptRoot\Playlist.exe")
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$ico = "$root\src\app.ico"

if (-not (Test-Path $ico)) { & "$root\src\make-icon.ps1" -Out $ico }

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
# The Lite ones are the same files with LITE defined, for performance mode
foreach ($name in 'LiquidGlass', 'LiquidBackdrop', 'LiquidGlassLite', 'LiquidBackdropLite') {
$hlsl = [IO.File]::ReadAllBytes("$root\src\$($name -replace 'Lite$').hlsl")
if ($name -like '*Lite') { $hlsl = [Text.Encoding]::ASCII.GetBytes("#define LITE`n") + $hlsl }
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

$refs = 'System.dll', 'System.Core.dll', 'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll',
        'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'System.Drawing.dll' | ForEach-Object { "/r:$fw\$_" }
# Microsoft's WebView2, for web pages inside the window; unpacked by the program itself
$web = 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll' | ForEach-Object { "/resource:$root\src\webview2\$_,$_" }
$refs += 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll' | ForEach-Object { "/r:$root\src\webview2\$_" }
# Wi-Fi and Bluetooth: descriptions of what Windows itself offers. They are only read here; nothing is added to the program
$refs += 'Windows.Foundation', 'Windows.Devices', 'Windows.Networking', 'Windows.Security' | ForEach-Object { "/r:$env:WINDIR\System32\WinMetadata\$_.winmd" }
$refs += 'System.Runtime', 'System.Runtime.InteropServices.WindowsRuntime' | ForEach-Object { '/r:' + (Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\$_\*\$_.dll" | Select-Object -First 1).FullName }
# compiled under its internal name, which the built-in fonts are looked up by
$made = Join-Path $env:TEMP "playlist-build.$PID"
New-Item -ItemType Directory -Force $made | Out-Null
$src = Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName }

& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$made\EmuLauncher.exe" "/win32icon:$ico" `
    "/resource:$root\src\MainWindow.xaml,MainWindow.xaml" "/resource:$root\src\pads.txt,pads.txt" $shaderArgs "/resource:$fonts,EmuLauncher.g.resources" $web $refs $src
$ok = $LASTEXITCODE; Remove-Item ($shaders + $fonts)
if ($ok -ne 0) { throw "Build failed ($ok)" }
Copy-Item "$made\EmuLauncher.exe" $Out -Force
Remove-Item $made -Recurse -Force
"Built $Out"
