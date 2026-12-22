# Builds dist\PlaylistSetup.exe: the app, the optional cover upscaler and an uninstaller in one file.
# Uses only what ships with Windows. Without tools\realesrgan the setup is built without the upscaler.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$work = Join-Path $env:TEMP "playlist-setup.$PID"
$pack = "$work\pack"
New-Item -ItemType Directory -Force "$pack\licenses", "$root\dist" | Out-Null
try {
    & "$root\build.ps1" -Out "$pack\Playlist.exe"

    $refs = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll' | ForEach-Object { "/r:$fw\$_" }
    $common = '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001', "/win32icon:$root\src\app.ico"
    & "$fw\csc.exe" $common "/out:$pack\Uninstall.exe" $refs "$PSScriptRoot\Setup.cs"
    if ($LASTEXITCODE -ne 0) { throw "Uninstaller failed ($LASTEXITCODE)" }

    $files = 'realesrgan-ncnn-vulkan.exe', 'vcomp140.dll', 'models\realesrgan-x4plus.bin', 'models\realesrgan-x4plus.param'
    if (Test-Path "$root\tools\realesrgan\$($files[0])") {
        New-Item -ItemType Directory -Force "$pack\tools\realesrgan\models" | Out-Null
        foreach ($f in $files) { Copy-Item "$root\tools\realesrgan\$f" "$pack\tools\realesrgan\$f" }
    }
    Copy-Item "$root\src\fonts\*-OFL.txt", "$root\THIRD-PARTY.txt" "$pack\licenses"
    foreach ($f in 'LICENSE', 'NOTICE') { Copy-Item "$root\src\webview2\$f.txt" "$pack\licenses\WebView2-$f.txt" }

    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($pack, "$work\payload.zip", 'Optimal', $false)
    & "$fw\csc.exe" $common "/out:$root\dist\PlaylistSetup.exe" "/resource:$work\payload.zip,payload.zip" $refs "$PSScriptRoot\Setup.cs"
    if ($LASTEXITCODE -ne 0) { throw "Setup failed ($LASTEXITCODE)" }
}
finally { Remove-Item $work -Recurse -Force }
$out = Get-Item "$root\dist\PlaylistSetup.exe"
"Built $($out.FullName), $([math]::Round($out.Length / 1MB, 1)) MB, SHA-256 $((Get-FileHash $out.FullName).Hash)"
