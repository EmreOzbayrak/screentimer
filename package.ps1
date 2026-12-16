param(
    [string]$BuildDirectory = 'dist',
    [string]$OutputDirectory = 'artifacts',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.4.2',
    [string]$CertificateThumbprint,
    [string]$TimestampServer = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$root = $PSScriptRoot
$sourceFiles = @('.gitignore', '.gitattributes', '.editorconfig', '.config/dotnet-tools.json', 'CONTRIBUTING.md', 'README.md', 'LICENSE', 'PRIVACY.md', 'SECURITY.md', 'PUBLISHING.md', 'build.ps1', 'install.ps1', 'package.ps1', 'dist/.gitkeep')
$sourceFiles += @('ml/inspect_data.py', 'ml/evaluate_native.py', 'ml/ModelEvaluation.cs')
$sourceFiles += @('update.ps1','uninstall.ps1')
$sourceFiles += @('package-msix.ps1', 'packaging/msix/AppxManifest.xml', 'packaging/msix/store-identity.json', 'docs/microsoft-store.md')
$sourceFiles += @('browser/firefox/manifest.json','browser/firefox/status.js')
foreach ($folder in @('src', 'tests', 'scripts', '.github', '.githooks')) {
    $sourceFiles += Get-ChildItem -LiteralPath (Join-Path $root $folder) -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\','/') }
}
foreach ($file in $sourceFiles) { if (-not (Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) { throw "Missing source: $file" } }
& (Join-Path $root 'scripts/Check-Secrets.ps1') -Files $sourceFiles
$build = Join-Path $root $BuildDirectory
$output = Join-Path $root $OutputDirectory
New-Item -ItemType Directory -Path $output -Force | Out-Null
$stage = Join-Path $output ('stage-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$releaseFiles = @('ScreenTime.exe', 'ScreenTime.exe.config', 'install.ps1', 'update.ps1','uninstall.ps1','README.md', 'LICENSE', 'PRIVACY.md', 'SECURITY.md')
foreach ($name in $releaseFiles) {
    $from = if ($name -like 'ScreenTime.exe*') { Join-Path $build $name } else { Join-Path $root $name }
    Copy-Item -LiteralPath $from -Destination (Join-Path $stage $name)
}
Write-Output 'Bundling optional Firefox developer add-on sources.'
New-Item -ItemType Directory -Path (Join-Path $stage 'browser/firefox') -Force | Out-Null
foreach($name in @('browser/firefox/manifest.json','browser/firefox/status.js')){
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination (Join-Path $stage $name)
    $releaseFiles += $name
}
if ($CertificateThumbprint) {
    $certificate = Get-Item -LiteralPath ('Cert:\CurrentUser\My\' + $CertificateThumbprint)
    if (-not $certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date) -or $certificate.NotBefore -gt (Get-Date)) { throw 'A current code-signing certificate with its private key is required.' }
    if (-not ($certificate.EnhancedKeyUsageList | Where-Object { $_.ObjectId -eq '1.3.6.1.5.5.7.3.3' })) { throw 'Certificate does not permit code signing.' }
    foreach ($name in @('ScreenTime.exe', 'install.ps1','uninstall.ps1','update.ps1')) {
        $signature = Set-AuthenticodeSignature -LiteralPath (Join-Path $stage $name) -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer $TimestampServer
        if ($signature.Status -ne 'Valid' -or -not $signature.TimeStamperCertificate) { throw "Signing or trusted timestamp failed for $name." }
    }
} else { Write-Output 'Unsigned build: no signing certificate supplied. No publisher identity claim is made.' }
function Write-Zip([string]$Base, [string[]]$Names, [string]$Path) {
    $file = [IO.File]::Open($Path, [IO.FileMode]::Create)
    $zip = New-Object IO.Compression.ZipArchive($file, [IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        foreach ($name in ($Names | Sort-Object -Unique)) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $Base $name), $name.Replace('\','/'), [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $zip.Dispose(); $file.Dispose() }
}
$release = Join-Path $output "ScreenTime-$Version-windows.zip"
$source = Join-Path $output "ScreenTime-$Version-source.zip"
Write-Zip $stage $releaseFiles $release
Write-Zip $root $sourceFiles $source
$standalone = Join-Path $output 'ScreenTime.exe'
Copy-Item -LiteralPath (Join-Path $stage 'ScreenTime.exe') -Destination $standalone -Force
@($standalone, $release, $source) | ForEach-Object { $hash = Get-FileHash -LiteralPath $_ -Algorithm SHA256; "$($hash.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_))" } | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
Write-Output "Standalone app: $standalone"
Write-Output "Release ZIP: $release"
Write-Output "Source ZIP: $source"
