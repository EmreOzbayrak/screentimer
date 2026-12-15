param(
    [string]$BuildDirectory = 'dist',
    [string]$OutputDirectory = 'artifacts',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$IdentityFile = 'packaging/msix/store-identity.json',
    [switch]$LayoutOnly
)
# Builds an unsigned MSIX for Microsoft Store upload. The Store signs the
# package itself, so no certificate is needed. Run build.ps1 first.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = $PSScriptRoot
$build = Join-Path $root $BuildDirectory
$output = Join-Path $root $OutputDirectory
foreach ($name in @('ScreenTime.exe', 'ScreenTime.exe.config')) {
    if (-not (Test-Path -LiteralPath (Join-Path $build $name) -PathType Leaf)) { throw "Missing $name in $build. Run build.ps1 first." }
}
if (-not $Version) {
    $info = Get-Content -LiteralPath (Join-Path $root 'src/AssemblyInfo.cs') -Raw
    if ($info -notmatch 'AssemblyFileVersion\("(\d+\.\d+\.\d+)\.\d+"\)') { throw 'Could not read the app version from src/AssemblyInfo.cs.' }
    $Version = $Matches[1]
}
# The Store requires the fourth version part to be zero.
$packageVersion = "$Version.0"

$identity = Get-Content -LiteralPath (Join-Path $root $IdentityFile) -Raw | ConvertFrom-Json
foreach ($field in @('IdentityName', 'Publisher', 'PublisherDisplayName', 'DisplayName')) {
    if ([string]::IsNullOrWhiteSpace($identity.$field)) { throw "$IdentityFile is missing $field." }
}
if ($identity.IdentityName -notmatch '^[A-Za-z0-9.-]{3,50}$') { throw 'IdentityName must be 3-50 letters, digits, dots or dashes.' }
if ($identity.Publisher -notmatch '^CN=') { throw 'Publisher must start with CN=, exactly as Partner Center shows it.' }
if ($identity.IdentityName -eq 'ScreenTime.LocalTest') { Write-Warning 'Using the local test identity. Paste your Partner Center values into store-identity.json before a Store upload.' }

function Find-SdkTool([string]$Name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $tool = Get-ChildItem -LiteralPath $kits -Directory -Filter '10.*' -ErrorAction SilentlyContinue |
        Sort-Object { [Version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$Name" } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    if (-not $tool) { throw "$Name was not found. Install the free Windows SDK (it includes MSIX tools)." }
    return $tool
}

function Save-Logo([int]$Width, [int]$Height, [double]$Fill, [string]$Path) {
    # Same mint clock as the tray icon drawn in App.cs, scaled up.
    $bitmap = New-Object System.Drawing.Bitmap($Width, $Height)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $g.Clear([System.Drawing.Color]::Transparent)
            $diameter = [Math]::Min($Width, $Height) * $Fill
            $k = $diameter / 28.0
            $cx = $Width / 2.0
            $cy = $Height / 2.0
            $fillBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(168, 234, 203))
            $g.FillEllipse($fillBrush, [single]($cx - $diameter / 2), [single]($cy - $diameter / 2), [single]$diameter, [single]$diameter)
            $fillBrush.Dispose()
            $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(21, 44, 50), [single][Math]::Max(1.5, 2.5 * $k))
            $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            $g.DrawLine($pen, [single]$cx, [single]($cy - 8 * $k), [single]$cx, [single]($cy + 1 * $k))
            $g.DrawLine($pen, [single]$cx, [single]($cy + 1 * $k), [single]($cx + 6 * $k), [single]($cy + 4 * $k))
            $pen.Dispose()
        } finally { $g.Dispose() }
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
}

New-Item -ItemType Directory -Force -Path $output | Out-Null
$layout = Join-Path $output 'msix-layout'
if (Test-Path -LiteralPath $layout) { Remove-Item -LiteralPath $layout -Recurse -Force }
$assets = Join-Path $layout 'Assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null
foreach ($name in @('ScreenTime.exe', 'ScreenTime.exe.config')) { Copy-Item -LiteralPath (Join-Path $build $name) -Destination $layout }
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $layout

# Icons are drawn at build time so the repository holds no binary images.
foreach ($scale in @(100, 200, 400)) {
    $f = $scale / 100
    Save-Logo (44 * $f) (44 * $f) 0.86 (Join-Path $assets "Square44x44Logo.scale-$scale.png")
    Save-Logo (150 * $f) (150 * $f) 0.5 (Join-Path $assets "Square150x150Logo.scale-$scale.png")
    Save-Logo (310 * $f) (150 * $f) 0.5 (Join-Path $assets "Wide310x150Logo.scale-$scale.png")
    Save-Logo (50 * $f) (50 * $f) 0.9 (Join-Path $assets "StoreLogo.scale-$scale.png")
}
foreach ($size in @(16, 24, 32, 48, 256)) {
    Save-Logo $size $size 0.92 (Join-Path $assets "Square44x44Logo.targetsize-$size.png")
    Save-Logo $size $size 0.92 (Join-Path $assets "Square44x44Logo.targetsize-${size}_altform-unplated.png")
}

$manifest = Get-Content -LiteralPath (Join-Path $root 'packaging/msix/AppxManifest.xml') -Raw
$values = @{
    IdentityName = $identity.IdentityName
    Publisher = $identity.Publisher
    PublisherDisplayName = $identity.PublisherDisplayName
    DisplayName = $identity.DisplayName
    Version = $packageVersion
}
foreach ($key in $values.Keys) { $manifest = $manifest.Replace("{{$key}}", [Security.SecurityElement]::Escape([string]$values[$key])) }
if ($manifest -match '\{\{\w+\}\}') { throw "Unfilled manifest value: $($Matches[0])" }
[xml]$manifest | Out-Null
[IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding($false)))

$makepri = Find-SdkTool 'makepri.exe'
$work = Join-Path $output ('msix-work-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $config = Join-Path $work 'priconfig.xml'
    & $makepri createconfig /cf $config /dq en-US /pv 10.0.0 /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'makepri createconfig failed.' }
    & $makepri new /pr $layout /cf $config /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'makepri new failed.' }
} finally { Remove-Item -LiteralPath $work -Recurse -Force }

if ($LayoutOnly) {
    Write-Output "Package layout: $layout"
    Write-Output "Test it with Developer Mode on: Add-AppxPackage -Register `"$layout\AppxManifest.xml`""
    return
}
$makeappx = Find-SdkTool 'makeappx.exe'
$package = Join-Path $output "ScreenTime-$Version-x64.msix"
& $makeappx pack /o /h SHA256 /d $layout /p $package
if ($LASTEXITCODE -ne 0) { throw 'makeappx pack failed.' }
Write-Output "Unsigned Store package: $package"
