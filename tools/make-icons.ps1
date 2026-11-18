# Generates 24x24 transparent PNG icons into src/DID.RirKit.GH/Resources
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\DID.RirKit.GH\Resources'
New-Item -ItemType Directory -Force $out | Out-Null
$out = (Resolve-Path $out).Path

function New-Icon($name, [scriptblock]$draw) {
    $bmp = New-Object System.Drawing.Bitmap 24, 24, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    & $draw $g
    $g.Dispose()
    $bmp.Save((Join-Path $out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
function P($hex, $w) { $p = New-Object System.Drawing.Pen ([System.Drawing.ColorTranslator]::FromHtml($hex)), $w; $p.LineJoin = 'Round'; $p.StartCap='Round'; $p.EndCap='Round'; $p }
function B($hex) { New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml($hex)) }
function Pt($x, $y) { New-Object System.Drawing.PointF ([single]$x), ([single]$y) }

$dark = '#2B2B2B'
$blue = '#2E86DE'
$orange = '#F39C12'
$green = '#27AE60'
$red = '#E74C3C'

# SlopedFloor: tilted slab (parallelogram) + slope arrow
New-Icon 'SlopedFloor' {
    param($g)
    $pts = [System.Drawing.PointF[]]@((Pt 2 16), (Pt 14 8), (Pt 22 11), (Pt 10 20))
    $g.FillPolygon((B '#CFE4F8'), $pts)
    $g.DrawPolygon((P $dark 1.6), $pts)
    $g.DrawLine((P $blue 2), (Pt 3 21), (Pt 21 21))
    $g.DrawLine((P $orange 2), (Pt 4 6), (Pt 12 3))
    $g.FillPolygon((B $orange), [System.Drawing.PointF[]]@((Pt 13 2.5), (Pt 9 1.5), (Pt 10.5 5.5)))
}

# Pipe: diagonal pipe with two open ends and a highlight
New-Icon 'Pipe' {
    param($g)
    $g.DrawLine((P $dark 8), (Pt 4 19), (Pt 20 5))
    $g.DrawLine((P '#9DB7D1' 5), (Pt 4 19), (Pt 20 5))
    $g.DrawLine((P '#FFFFFF' 1.2), (Pt 6 16.5), (Pt 17 7))
    $g.FillEllipse((B $blue), 1, 16, 6, 6)
    $g.FillEllipse((B $blue), 17, 2, 6, 6)
}

# SplitPipeCurves: a line cut by scissor ticks into segments with colored dots
New-Icon 'SplitPipeCurves' {
    param($g)
    $g.DrawLine((P $dark 2), (Pt 2 18), (Pt 9 18))
    $g.DrawLine((P $dark 2), (Pt 9 18), (Pt 9 8))
    $g.DrawLine((P $dark 2), (Pt 9 8), (Pt 21 8))
    $g.DrawLine((P $red 2), (Pt 5 14), (Pt 13 22))
    $g.DrawLine((P $red 2), (Pt 13 14), (Pt 5 22))
    foreach ($p in @((Pt 2 18),(Pt 9 8),(Pt 21 8))) { $g.FillEllipse((B $orange), $p.X-2.2, $p.Y-2.2, 4.4, 4.4) }
}

# PipeConnection: elbow fitting joining two pipes
New-Icon 'PipeConnection' {
    param($g)
    $g.DrawLine((P $dark 7), (Pt 2 20), (Pt 12 20))
    $g.DrawLine((P $dark 7), (Pt 12 20), (Pt 12 4))
    $g.DrawLine((P '#9DB7D1' 4), (Pt 2 20), (Pt 12 20))
    $g.DrawLine((P '#9DB7D1' 4), (Pt 12 20), (Pt 12 4))
    $g.FillEllipse((B $green), 8, 16, 8, 8)
    $g.DrawEllipse((P $dark 1.2), 8, 16, 8, 8)
    $g.DrawLine((P $green 2.2), (Pt 17 8), (Pt 22 8))
    $g.DrawLine((P $green 2.2), (Pt 19.5 5.5), (Pt 19.5 10.5))
}

# PipeCap: open pipe end (ellipse) with a cap disc on top
New-Icon 'PipeCap' {
    param($g)
    $g.FillRectangle((B '#9DB7D1'), 2, 10, 14, 8)
    $g.DrawLine((P $dark 1.6), (Pt 2 10), (Pt 16 10))
    $g.DrawLine((P $dark 1.6), (Pt 2 18), (Pt 16 18))
    $g.FillEllipse((B '#9DB7D1'), 0, 10, 4, 8)
    $g.DrawEllipse((P $dark 1.6), 0.5, 10, 4, 8)
    $g.FillEllipse((B $orange), 14, 7, 8, 14)
    $g.DrawEllipse((P $dark 1.6), 14, 7, 8, 14)
}

# Duct: hollow blue rectangle (rectangular duct, end-on) with a flow arrow
New-Icon 'Duct' {
    param($g)
    $g.FillRectangle((B '#E8F1FB'), 3, 5, 18, 10)
    $g.DrawRectangle((P $blue 2.4), 3, 5, 18, 10)
    $g.DrawRectangle((P $dark 1), 6, 8, 12, 4)
    $g.DrawLine((P $orange 2), (Pt 3 20), (Pt 18 20))
    $g.FillPolygon((B $orange), [System.Drawing.PointF[]]@((Pt 22 20), (Pt 17 16.5), (Pt 17 23.5)))
}

# DuctConnection: rectangular duct elbow with a green joint marker and plus
New-Icon 'DuctConnection' {
    param($g)
    $g.DrawLine((P $blue 8), (Pt 2 20), (Pt 12 20))
    $g.DrawLine((P $blue 8), (Pt 12 20), (Pt 12 4))
    $g.DrawLine((P '#E8F1FB' 4), (Pt 2 20), (Pt 12 20))
    $g.DrawLine((P '#E8F1FB' 4), (Pt 12 20), (Pt 12 4))
    $g.FillEllipse((B $green), 8, 16, 8, 8)
    $g.DrawEllipse((P $dark 1.2), 8, 16, 8, 8)
    $g.DrawLine((P $green 2.2), (Pt 17 8), (Pt 22 8))
    $g.DrawLine((P $green 2.2), (Pt 19.5 5.5), (Pt 19.5 10.5))
}

# SlopedRailing: sloped top rail, posts, balusters
New-Icon 'SlopedRailing' {
    param($g)
    $g.DrawLine((P $dark 2.4), (Pt 2 17), (Pt 22 6))
    $g.DrawLine((P $dark 2.4), (Pt 2 21), (Pt 22 21))
    foreach ($x in 4,9,14,19) {
        $y = 17 - ($x - 2) * 11 / 20
        $w = 1.4; if ($x -eq 4 -or $x -eq 19) { $w = 2.6 }
        $g.DrawLine((P $(if ($w -gt 2) { $dark } else { $green }) $w), (Pt $x ($y + 1)), (Pt $x 21))
    }
}
Get-ChildItem $out -Filter *.png | ForEach-Object { "$($_.Name) $($_.Length)" }
