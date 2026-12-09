# Genera src/VisualizadorMD/app.ico (16 a 256 px) con el logo "M↓".
param([string]$Out = (Join-Path $PSScriptRoot '..\src\VisualizadorMD\app.ico'))
Add-Type -AssemblyName System.Drawing

# Contorno del logo en el sistema de coordenadas del SVG de ejemplo (208x128).
$m     = @(30,98, 30,30, 50,30, 70,55, 90,30, 110,30, 110,98, 90,98, 90,59, 70,84, 50,59, 50,98)
$arrow = @(155,98, 125,65, 145,65, 145,30, 165,30, 165,65, 185,65)

function New-Png([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $r = [single]($s * 0.18)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, 2*$r, 2*$r, 180, 90); $path.AddArc($s-1-2*$r, 0, 2*$r, 2*$r, 270, 90)
    $path.AddArc($s-1-2*$r, $s-1-2*$r, 2*$r, 2*$r, 0, 90); $path.AddArc(0, $s-1-2*$r, 2*$r, 2*$r, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(37, 99, 235))), $path)

    $scale = $s * 0.76 / 155; $ox = ($s - 155*$scale)/2 - 30*$scale; $oy = ($s - 68*$scale)/2 - 30*$scale
    foreach ($poly in @($m, $arrow)) {
        $pts = for ($i = 0; $i -lt $poly.Count; $i += 2) {
            New-Object System.Drawing.PointF ([single]($ox + $poly[$i]*$scale)), ([single]($oy + $poly[$i+1]*$scale))
        }
        $g.FillPolygon([System.Drawing.Brushes]::White, [System.Drawing.PointF[]]$pts)
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) { ,(New-Png $s) }

$fs = [System.IO.File]::Create($Out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
"Icono generado: $Out"
