[CmdletBinding()]
param(
    [string] $SourcePath = (Join-Path $PSScriptRoot 'brand/autocast-logo-transparent.png'),
    [string] $OutputPath = (Join-Path $PSScriptRoot 'brand')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-TransparentBitmap {
    param(
        [Parameter(Mandatory)] [int] $Width,
        [Parameter(Mandatory)] [int] $Height
    )

    $bitmap = [System.Drawing.Bitmap]::new(
        $Width,
        $Height,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb
    )
    $bitmap.SetResolution(96, 96)
    return $bitmap
}

function Get-AlphaBounds {
    param(
        [Parameter(Mandatory)] [System.Drawing.Bitmap] $Bitmap,
        [int] $MaximumX = -1,
        [byte] $MinimumAlpha = 4
    )

    if ($MaximumX -lt 0 -or $MaximumX -ge $Bitmap.Width) {
        $MaximumX = $Bitmap.Width - 1
    }

    $minimumX = $Bitmap.Width
    $minimumY = $Bitmap.Height
    $maximumFoundX = -1
    $maximumFoundY = -1

    for ($y = 0; $y -lt $Bitmap.Height; $y++) {
        for ($x = 0; $x -le $MaximumX; $x++) {
            if ($Bitmap.GetPixel($x, $y).A -le $MinimumAlpha) {
                continue
            }

            if ($x -lt $minimumX) { $minimumX = $x }
            if ($x -gt $maximumFoundX) { $maximumFoundX = $x }
            if ($y -lt $minimumY) { $minimumY = $y }
            if ($y -gt $maximumFoundY) { $maximumFoundY = $y }
        }
    }

    if ($maximumFoundX -lt 0) {
        throw 'The source image contains no visible pixels.'
    }

    return [System.Drawing.Rectangle]::new(
        $minimumX,
        $minimumY,
        $maximumFoundX - $minimumX + 1,
        $maximumFoundY - $minimumY + 1
    )
}

function Copy-CroppedImage {
    param(
        [Parameter(Mandatory)] [System.Drawing.Bitmap] $Source,
        [Parameter(Mandatory)] [System.Drawing.Rectangle] $Bounds,
        [Parameter(Mandatory)] [int] $Padding
    )

    $destination = New-TransparentBitmap `
        -Width ($Bounds.Width + (2 * $Padding)) `
        -Height ($Bounds.Height + (2 * $Padding))
    $graphics = [System.Drawing.Graphics]::FromImage($destination)

    try {
        $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $target = [System.Drawing.Rectangle]::new($Padding, $Padding, $Bounds.Width, $Bounds.Height)
        $graphics.DrawImage($Source, $target, $Bounds, [System.Drawing.GraphicsUnit]::Pixel)
    }
    finally {
        $graphics.Dispose()
    }

    return $destination
}

function Resize-OnSquareCanvas {
    param(
        [Parameter(Mandatory)] [System.Drawing.Bitmap] $Source,
        [Parameter(Mandatory)] [int] $Size,
        [double] $FillRatio = 0.82
    )

    $destination = New-TransparentBitmap -Width $Size -Height $Size
    $maximumWidth = [int] [Math]::Floor($Size * $FillRatio)
    $maximumHeight = [int] [Math]::Floor($Size * $FillRatio)
    $scale = [Math]::Min($maximumWidth / $Source.Width, $maximumHeight / $Source.Height)
    $width = [Math]::Max(1, [int] [Math]::Round($Source.Width * $scale))
    $height = [Math]::Max(1, [int] [Math]::Round($Source.Height * $scale))
    $x = [int] [Math]::Floor(($Size - $width) / 2)
    $y = [int] [Math]::Floor(($Size - $height) / 2)
    $target = [System.Drawing.Rectangle]::new($x, $y, $width, $height)

    $graphics = [System.Drawing.Graphics]::FromImage($destination)
    try {
        $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $graphics.DrawImage($Source, $target)
    }
    finally {
        $graphics.Dispose()
    }

    return $destination
}

function Save-Png {
    param(
        [Parameter(Mandatory)] [System.Drawing.Bitmap] $Bitmap,
        [Parameter(Mandatory)] [string] $Path
    )

    $Bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
}

function Write-IcoFile {
    param(
        [Parameter(Mandatory)] [hashtable] $PngBySize,
        [Parameter(Mandatory)] [string] $Path
    )

    $sizes = @($PngBySize.Keys | Sort-Object { [int] $_ })
    $streams = @()

    try {
        foreach ($size in $sizes) {
            $stream = [System.IO.MemoryStream]::new()
            $PngBySize[$size].Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            $streams += $stream
        }

        $file = [System.IO.File]::Create($Path)
        $writer = [System.IO.BinaryWriter]::new($file)
        try {
            $writer.Write([uint16] 0)
            $writer.Write([uint16] 1)
            $writer.Write([uint16] $sizes.Count)

            $offset = 6 + (16 * $sizes.Count)
            for ($index = 0; $index -lt $sizes.Count; $index++) {
                $size = [int] $sizes[$index]
                $encodedSize = if ($size -eq 256) { 0 } else { $size }
                $writer.Write([byte] $encodedSize)
                $writer.Write([byte] $encodedSize)
                $writer.Write([byte] 0)
                $writer.Write([byte] 0)
                $writer.Write([uint16] 1)
                $writer.Write([uint16] 32)
                $writer.Write([uint32] $streams[$index].Length)
                $writer.Write([uint32] $offset)
                $offset += [int] $streams[$index].Length
            }

            foreach ($stream in $streams) {
                $writer.Write($stream.ToArray())
            }
        }
        finally {
            $writer.Dispose()
            $file.Dispose()
        }
    }
    finally {
        foreach ($stream in $streams) {
            $stream.Dispose()
        }
    }
}

$resolvedSource = (Resolve-Path -LiteralPath $SourcePath).Path
[System.IO.Directory]::CreateDirectory($OutputPath) | Out-Null
$iconPath = Join-Path $OutputPath 'icons'
[System.IO.Directory]::CreateDirectory($iconPath) | Out-Null

$source = [System.Drawing.Bitmap]::FromFile($resolvedSource)
try {
    $fullBounds = Get-AlphaBounds -Bitmap $source
    $horizontal = Copy-CroppedImage -Source $source -Bounds $fullBounds -Padding 48

    try {
        Save-Png -Bitmap $horizontal -Path (Join-Path $OutputPath 'autocast-logo-horizontal.png')

        $onDark = [System.Drawing.Bitmap] $horizontal.Clone()
        try {
            # Convert the dark navy "Auto" glyphs to white. The wider x-range
            # covers the curved edge of the final "o"; the color guard prevents
            # the adjacent blue-gradient "C" from being recolored.
            $autoStart = [Math]::Max(0, 690 - $fullBounds.X + 48)
            $autoEnd = [Math]::Min($onDark.Width - 1, 1400 - $fullBounds.X + 48)
            for ($y = 0; $y -lt $onDark.Height; $y++) {
                for ($x = $autoStart; $x -le $autoEnd; $x++) {
                    $pixel = $onDark.GetPixel($x, $y)
                    $maximumChannel = [Math]::Max($pixel.R, [Math]::Max($pixel.G, $pixel.B))
                    $minimumChannel = [Math]::Min($pixel.R, [Math]::Min($pixel.G, $pixel.B))
                    if (
                        $pixel.A -gt 8 -and
                        $maximumChannel -lt 110 -and
                        ($maximumChannel - $minimumChannel) -lt 65
                    ) {
                        $onDark.SetPixel(
                            $x,
                            $y,
                            [System.Drawing.Color]::FromArgb($pixel.A, 255, 255, 255)
                        )
                    }
                }
            }
            Save-Png -Bitmap $onDark -Path (Join-Path $OutputPath 'autocast-logo-horizontal-on-dark.png')
        }
        finally {
            $onDark.Dispose()
        }
    }
    finally {
        $horizontal.Dispose()
    }

    $markBounds = Get-AlphaBounds -Bitmap $source -MaximumX 690
    $mark = Copy-CroppedImage -Source $source -Bounds $markBounds -Padding 12
    try {
        $sizes = @(1024, 512, 192, 180, 48, 32, 16)
        $bitmaps = @{}
        try {
            foreach ($size in $sizes) {
                $bitmap = Resize-OnSquareCanvas -Source $mark -Size $size
                $bitmaps[$size] = $bitmap
            }

            Save-Png -Bitmap $bitmaps[1024] -Path (Join-Path $OutputPath 'autocast-mark-1024.png')
            Save-Png -Bitmap $bitmaps[512] -Path (Join-Path $iconPath 'app-icon-512.png')
            Save-Png -Bitmap $bitmaps[192] -Path (Join-Path $iconPath 'app-icon-192.png')
            Save-Png -Bitmap $bitmaps[180] -Path (Join-Path $iconPath 'apple-touch-icon-180.png')
            Save-Png -Bitmap $bitmaps[48] -Path (Join-Path $iconPath 'favicon-48x48.png')
            Save-Png -Bitmap $bitmaps[32] -Path (Join-Path $iconPath 'favicon-32x32.png')
            Save-Png -Bitmap $bitmaps[16] -Path (Join-Path $iconPath 'favicon-16x16.png')
            Write-IcoFile -PngBySize @{
                16 = $bitmaps[16]
                32 = $bitmaps[32]
                48 = $bitmaps[48]
            } -Path (Join-Path $iconPath 'favicon.ico')
        }
        finally {
            foreach ($bitmap in $bitmaps.Values) {
                $bitmap.Dispose()
            }
        }
    }
    finally {
        $mark.Dispose()
    }
}
finally {
    $source.Dispose()
}

Get-ChildItem -LiteralPath $OutputPath -Recurse -File |
    Sort-Object FullName |
    Select-Object FullName, Length
