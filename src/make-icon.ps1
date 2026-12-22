# Draws app.ico: a play sign cut into three lines, like the entries of a playlist. Each size is drawn on its own pixel grid.
param([string]$Out = "$PSScriptRoot\app.ico")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$inv = [Globalization.CultureInfo]::InvariantCulture

function Draw([int]$n) {
    $ink = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(13, 13, 15))
    $rim = New-Object Windows.Media.Pen (New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromArgb(56, 255, 255, 255))), ([Math]::Max(1, $n / 128))
    $edge = if ($n -ge 48) { [Math]::Round($n / 32) } else { 0 }
    $side = $n - 2 * $edge
    # outer line, middle line, gap: whole pixels chosen per size, so that they stay sharp and the sign keeps its proportions
    $outer, $middle, $gap = @{ 16 = 3, 2, 1; 20 = 3, 4, 1; 24 = 4, 4, 1; 32 = 5, 6, 2; 40 = 7, 6, 2; 48 = 8, 6, 2; 64 = 10, 10, 3; 128 = 20, 20, 6; 256 = 40, 40, 12 }[$n]
    $high = 2 * $outer + $middle + 2 * $gap
    $top = ($n - $high) / 2
    $rows = @(@($top, $outer), @(($top + $outer + $gap), $middle), @(($top + $high - $outer), $outer))
    $wide = $high * 0.9
    $left = [Math]::Round(($n - $wide) / 2 + $n * 0.035)
    $r = $high * 0.075   # rounding of the corners
    $v = New-Object Windows.Media.DrawingVisual
    $dc = $v.RenderOpen()
    $round = $side * 0.225; $half = $rim.Thickness / 2
    $dc.DrawRoundedRectangle($ink, $null, (New-Object Windows.Rect $edge, $edge, $side, $side), $round, $round)
    $dc.DrawRoundedRectangle($null, $rim, (New-Object Windows.Rect ($edge + $half), ($edge + $half), ($side - 2 * $half), ($side - 2 * $half)), ($round - $half), ($round - $half))
    $clip = New-Object Windows.Media.GeometryGroup
    foreach ($row in $rows) { $clip.Children.Add((New-Object Windows.Media.RectangleGeometry (New-Object Windows.Rect 0, $row[0], $n, $row[1]))) }
    $dc.PushClip($clip)
    # the triangle is drawn smaller and its outline, with round joins, brings it to full size
    $a = $left + $r; $b = $top + $r * 1.7; $c = $left + $wide - $r * 1.15; $d = $top + $high - $r * 1.7; $m = $n / 2
    $path = [Windows.Media.Geometry]::Parse([string]::Format($inv, 'M{0},{1} L{2},{3} L{0},{4} Z', $a, $b, $c, $m, $d))
    $pen = New-Object Windows.Media.Pen ([Windows.Media.Brushes]::White), (2 * $r); $pen.LineJoin = 'Round'
    $dc.DrawGeometry([Windows.Media.Brushes]::White, $pen, $path)
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $n, $n, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($v)
    $bmp
}

$images = foreach ($n in 16, 20, 24, 32, 40, 48, 64, 128, 256) {
    $bmp = Draw $n
    $ms = New-Object IO.MemoryStream
    if ($n -eq 256) {
        $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
        $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
        $png.Save($ms)
    }
    else {
        # 32-bit BMP entry: header, bottom-up BGRA pixels, empty mask
        $flat = New-Object Windows.Media.Imaging.FormatConvertedBitmap $bmp, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
        $px = New-Object byte[] ($n * $n * 4); $flat.CopyPixels($px, $n * 4, 0)
        $w = New-Object IO.BinaryWriter $ms
        $w.Write([uint32]40); $w.Write([int]$n); $w.Write([int](2 * $n)); $w.Write([uint16]1); $w.Write([uint16]32)
        foreach ($i in 1..6) { $w.Write([uint32]0) }
        for ($y = $n - 1; $y -ge 0; $y--) { $w.Write($px, $y * $n * 4, $n * 4) }
        $w.Write((New-Object byte[] ([int][Math]::Ceiling($n / 32) * 4 * $n)))
    }
    @{ Size = $n; Bytes = $ms.ToArray() }
}
$file = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$at = 6 + 16 * $images.Count
foreach ($i in $images) {
    $w.Write([byte]($i.Size % 256)); $w.Write([byte]($i.Size % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$i.Bytes.Length); $w.Write([uint32]$at); $at += $i.Bytes.Length
}
foreach ($i in $images) { $w.Write([byte[]]$i.Bytes) }
[IO.File]::WriteAllBytes($Out, $file.ToArray())