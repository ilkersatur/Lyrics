# Uygulama simgesini (app.ico) üretir: koyu yuvarlak kare üzerinde üç söz satırı (ortadaki vurgulu).
# Kullanım: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
param([string]$Out = (Join-Path $PSScriptRoot '..\app.ico'))

Add-Type -AssemblyName System.Drawing

function New-RoundPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min(2 * $r, [Math]::Min($w, $h))
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-LyricsPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $m = [float]($s * 0.04); $w = [float]($s - 2 * $m)
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0,0)), ([System.Drawing.PointF]::new($s,$s)), ([System.Drawing.Color]::FromArgb(58,44,92)), ([System.Drawing.Color]::FromArgb(22,20,36))
    $g.FillPath($bg, (New-RoundPath $m $m $w $w ([float]($s * 0.22))))

    $accent = [System.Drawing.Color]::FromArgb(180, 140, 255)
    $dim = [System.Drawing.Color]::FromArgb(150, 255, 255, 255)
    $pw = [Math]::Max(1.6, $s / 11.0)

    $p1 = New-Object System.Drawing.Pen $dim, $pw;              $p1.StartCap = 'Round'; $p1.EndCap = 'Round'
    $p2 = New-Object System.Drawing.Pen $accent, ($pw * 1.3);   $p2.StartCap = 'Round'; $p2.EndCap = 'Round'
    $g.DrawLine($p1, [float]($s * 0.30), [float]($s * 0.30), [float]($s * 0.70), [float]($s * 0.30))
    $g.DrawLine($p2, [float]($s * 0.20), [float]($s * 0.50), [float]($s * 0.80), [float]($s * 0.50))
    $g.DrawLine($p1, [float]($s * 0.26), [float]($s * 0.70), [float]($s * 0.74), [float]($s * 0.70))
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) { ,(New-LyricsPng $s) }

$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
Write-Host "Simge yazıldı: $Out"
