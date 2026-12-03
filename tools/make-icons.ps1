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
# Stairs: stepped profile with filled treads and a run arrow
New-Icon 'Stairs' {
    param($g)
    $pts = [System.Drawing.PointF[]]@((Pt 2 21), (Pt 2 17), (Pt 8 17), (Pt 8 12), (Pt 14 12), (Pt 14 7), (Pt 20 7), (Pt 20 21))
    $g.FillPolygon((B '#CFE4F8'), $pts)
    $g.DrawPolygon((P $dark 1.8), $pts)
    $g.DrawLine((P $orange 2), (Pt 3 14), (Pt 11 5))
    $g.FillPolygon((B $orange), [System.Drawing.PointF[]]@((Pt 13 3), (Pt 7.5 4.5), (Pt 11.5 8.5)))
}

# StairsRailing: stepped stair profile with sloped top rail and posts
New-Icon 'StairsRailing' {
    param($g)
    $g.DrawLine((P $dark 1.6), (Pt 2 21), (Pt 22 21))
    $g.DrawLine((P '#9DB7D1' 2.4), (Pt 2 20), (Pt 8 20))
    $g.DrawLine((P '#9DB7D1' 2.4), (Pt 8 16), (Pt 14 16))
    $g.DrawLine((P '#9DB7D1' 2.4), (Pt 14 12), (Pt 20 12))
    $g.DrawLine((P $dark 2.4), (Pt 3 8), (Pt 21 2))
    foreach ($x in 3,9,15,21) {
        $y = 8 - ($x - 3) / 3
        $w = 1.4; if ($x -eq 3 -or $x -eq 21) { $w = 2.6 }
        $yb = 19 - [math]::Floor(($x - 3) / 6) * 4 - 0
        $g.DrawLine((P $(if ($w -gt 2) { $dark } else { $green }) $w), (Pt $x $y), (Pt $x $yb))
    }
}
# SteelPlate: tilted steel plate with four corner holes
New-Icon 'SteelPlate' {
    param($g)
    $pts = [System.Drawing.PointF[]]@((Pt 2 15), (Pt 13 7), (Pt 22 10), (Pt 11 19))
    $g.FillPolygon((B '#B8C4CF'), $pts)
    $g.DrawPolygon((P $dark 1.6), $pts)
    foreach ($c in @((Pt 6 15), (Pt 13 10.5), (Pt 18 11), (Pt 11 16))) { $g.FillEllipse((B $dark), $c.X-1.2, $c.Y-1.2, 2.4, 2.4) }
}

# SteelBolts: bolt with hex head through a plate
New-Icon 'SteelBolts' {
    param($g)
    $g.FillRectangle((B '#B8C4CF'), 2, 11, 20, 4)
    $g.DrawRectangle((P $dark 1.2), 2, 11, 20, 4)
    $g.FillRectangle((B $dark), 10.5, 4, 3, 17)
    $g.FillRectangle((B $orange), 7, 2, 10, 4)
    $g.DrawRectangle((P $dark 1.2), 7, 2, 10, 4)
    $g.FillRectangle((B $orange), 8, 18, 8, 3)
    $g.DrawRectangle((P $dark 1.2), 8, 18, 8, 3)
}

# SteelAnchors: anchor rod with nut above a base plate
New-Icon 'SteelAnchors' {
    param($g)
    $g.FillRectangle((B '#B8C4CF'), 2, 8, 20, 3)
    $g.DrawRectangle((P $dark 1.2), 2, 8, 20, 3)
    $g.FillRectangle((B $dark), 10.5, 3, 3, 19)
    $g.FillRectangle((B $green), 8, 4, 8, 3)
    $g.DrawRectangle((P $dark 1.2), 8, 4, 8, 3)
    $g.DrawLine((P $dark 2), (Pt 12 22), (Pt 17 22))
}
# CurvedSteelPlate: bent steel plate with holes
New-Icon 'CurvedSteelPlate' {
    param($g)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddBezier((Pt 2 14), (Pt 6 4), (Pt 13 4), (Pt 17 11))
    $path.AddLine((Pt 17 11), (Pt 22 15))
    $path.AddBezier((Pt 22 15), (Pt 17 9), (Pt 11 10), (Pt 7 20))
    $path.CloseFigure()
    $g.FillPath((B '#B8C4CF'), $path)
    $g.DrawPath((P $dark 1.6), $path)
    foreach ($c in @((Pt 7 13), (Pt 11.5 9), (Pt 16.5 11))) { $g.FillEllipse((B $dark), $c.X-1.2, $c.Y-1.2, 2.4, 2.4) }
    $path.Dispose()
}

# FixtureConnection: horizontal branch pipe, a drop down to a sprinkler head, green joint marker
New-Icon 'FixtureConnection' {
    param($g)
    $g.DrawLine((P $dark 7), (Pt 2 5), (Pt 22 5))
    $g.DrawLine((P '#9DB7D1' 4), (Pt 2 5), (Pt 22 5))
    $g.DrawLine((P $dark 5), (Pt 12 5), (Pt 12 16))
    $g.DrawLine((P '#9DB7D1' 2.4), (Pt 12 6), (Pt 12 16))
    $g.FillEllipse((B $green), 9, 2, 6, 6)
    $g.DrawEllipse((P $dark 1.2), 9, 2, 6, 6)
    $g.FillPolygon((B $red), [System.Drawing.PointF[]]@((Pt 8 17), (Pt 16 17), (Pt 12 21)))
    $g.DrawPolygon((P $dark 1.2), [System.Drawing.PointF[]]@((Pt 8 17), (Pt 16 17), (Pt 12 21)))
    $g.DrawLine((P $blue 1.6), (Pt 6 22), (Pt 18 22))
}
Get-ChildItem $out -Filter *.png | ForEach-Object { "$($_.Name) $($_.Length)" }
