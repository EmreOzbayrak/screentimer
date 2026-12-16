# Renders fictional sample data and composes 1920x1080 Microsoft Store screenshots.
# Output goes to artifacts\store-screenshots (ignored by Git). Real history is never read.
param([string]$Executable = (Join-Path $PSScriptRoot '..\dist\ScreenTime.exe'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$panels = Join-Path $root 'artifacts\store-screenshots\panels'
$output = Join-Path $root 'artifacts\store-screenshots'
New-Item -ItemType Directory -Force $panels | Out-Null
$errorFile = Join-Path $env:TEMP 'ScreenTime-smoke-error.txt'
Remove-Item -LiteralPath $errorFile -ErrorAction SilentlyContinue
$process = Start-Process -FilePath $Executable -ArgumentList '--smoke-test', '--screenshots', "`"$panels`"" -PassThru
if (-not $process.WaitForExit(90000) -or $process.ExitCode -ne 0) {
    if (Test-Path -LiteralPath $errorFile) { Get-Content -LiteralPath $errorFile | Write-Error }
    throw 'Rendering sample screenshots failed.'
}

$slides = @(
    @{ File = '1-overview.png'; Panels = @('dashboard-apps.png'); Title = 'See where your time goes'; Text = 'Daily, weekly and monthly totals by category and app' },
    @{ File = '2-calendar.png'; Panels = @('calendar.png'); Title = 'Every day, on a calendar'; Text = 'Browse your full history by day, month and year' },
    @{ File = '3-resources.png'; Panels = @('app-details.png', 'background-apps.png'); Title = 'Know what each app costs'; Text = 'CPU, RAM and GPU for every app session' },
    @{ File = '4-insights.png'; Panels = @('insights.png'); Title = 'Spot your focus hours'; Text = 'Active hours, weekly trends and long focus runs' },
    @{ File = '5-privacy.png'; Panels = @('settings.png'); Title = 'Private by design'; Text = 'Encrypted on your PC. No account, no cloud.' }
)

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $path
}

foreach ($slide in $slides) {
    $bitmap = New-Object System.Drawing.Bitmap 1920, 1080
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $rect = New-Object System.Drawing.Rectangle 0, 0, 1920, 1080
    $background = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.ColorTranslator]::FromHtml('#15181C')), ([System.Drawing.ColorTranslator]::FromHtml('#1F2A2E')), 35
    $g.FillRectangle($background, $rect)

    $images = $slide.Panels | ForEach-Object { [System.Drawing.Image]::FromFile((Join-Path $panels $_)) }
    $height = 900
    $gap = 48
    $widths = $images | ForEach-Object { [int]($_.Width * $height / $_.Height) }
    $total = ($widths | Measure-Object -Sum).Sum + $gap * ($images.Count - 1)
    $x = 1920 - 110 - $total
    $y = (1080 - $height) / 2
    for ($i = 0; $i -lt $images.Count; $i++) {
        for ($s = 14; $s -ge 1; $s--) {
            $shadow = New-RoundedPath ($x - $s + 6) ($y - $s + 16) ($widths[$i] + 2 * $s) ($height + 2 * $s) (18 + $s)
            $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(9, 0, 0, 0))), $shadow)
        }
        $clip = New-RoundedPath $x $y $widths[$i] $height 18
        $g.SetClip($clip)
        $g.DrawImage($images[$i], $x, $y, $widths[$i], $height)
        $g.ResetClip()
        $x += $widths[$i] + $gap
    }

    $left = 130
    $textWidth = 1920 - 110 - $total - $left - 90
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#A8EACB'))), $left, 420, 72, 8)
    $titleFont = New-Object System.Drawing.Font 'Segoe UI Semibold', 56, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $textFont = New-Object System.Drawing.Font 'Segoe UI', 28, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $titleBox = New-Object System.Drawing.RectangleF $left, 452, $textWidth, 160
    $g.DrawString($slide.Title, $titleFont, [System.Drawing.Brushes]::White, $titleBox)
    $titleHeight = $g.MeasureString($slide.Title, $titleFont, [int]$textWidth).Height
    $textBox = New-Object System.Drawing.RectangleF $left, (452 + $titleHeight + 18), $textWidth, 140
    $g.DrawString($slide.Text, $textFont, (New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#A9B4B9'))), $textBox)

    $bitmap.Save((Join-Path $output $slide.File), [System.Drawing.Imaging.ImageFormat]::Png)
    $images | ForEach-Object { $_.Dispose() }
    $g.Dispose()
    $bitmap.Dispose()
    Write-Output (Join-Path $output $slide.File)
}
