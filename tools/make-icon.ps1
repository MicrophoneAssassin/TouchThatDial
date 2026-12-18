# Generates TouchThatDial/app.ico (a knob, like the tray icon) with PNG frames at several sizes.
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\TouchThatDial\app.ico'
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 32.0
    $rect = New-Object System.Drawing.RectangleF (1.5 * $k), (1.5 * $k), (29 * $k), (29 * $k)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 30, 30, 36))), $rect)
    $ringW = [Math]::Max(1.5, 2.8 * $k)
    $g.DrawEllipse((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 235, 235, 240)), $ringW), $rect)
    $a = (-90 + 0.55 * 135) * [Math]::PI / 180
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 160, 90, 230)), ([Math]::Max(2, 4 * $k))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawLine($pen, 16 * $k, 16 * $k, (16 + [Math]::Cos($a) * 10.5) * $k, (16 + [Math]::Sin($a) * 10.5) * $k)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    ,$ms.ToArray()
}
$fs = [System.IO.File]::Create($out); $w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close(); $fs.Close()
Write-Host "Wrote $out"
