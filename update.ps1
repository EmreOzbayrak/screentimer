# Installed only by explicit opt-in. Accept the same Authenticode signing key and a newer version.
$ErrorActionPreference='Stop'
$exe=Join-Path $PSScriptRoot 'ScreenTime.exe'
function Trusted-Key([string]$File){
    $sig=Get-AuthenticodeSignature -LiteralPath $File
    if($sig.Status -ne 'Valid' -or -not $sig.TimeStamperCertificate){throw 'A trusted, timestamped signature is required.'}
    return $sig.SignerCertificate.GetPublicKeyString()
}
$key=Trusted-Key $PSCommandPath
if((Trusted-Key $exe) -ne $key){throw 'Updater signer mismatch.'}
$installed=[version]([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion)
$repo='EmreOzbayrak/screentimer'
$release=Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -TimeoutSec 20
if($release.tag_name -notmatch '^v(\d+\.\d+\.\d+)$'){throw 'Invalid release tag.'}
$version=[version]($Matches[1]+'.0')
if($version -le $installed){return}
$temp=Join-Path $PSScriptRoot (([Guid]::NewGuid().ToString('N'))+'.exe')
try {
    Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/$repo/releases/download/$($release.tag_name)/ScreenTime.exe" -OutFile $temp -TimeoutSec 60
    $candidate=[IO.File]::OpenRead($temp)
    try {
        if((Trusted-Key $temp) -ne $key){throw 'Update signer mismatch.'}
        $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($temp)
        if($info.ProductName -ne 'ScreenTime' -or [version]$info.FileVersion -ne $version){throw 'Unexpected download.'}
        $expected=(Get-FileHash -InputStream $candidate -Algorithm SHA256).Hash
        $current=[IO.File]::OpenRead($exe)
        try {
            if((Trusted-Key $exe) -ne $key -or [version]([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion) -ne $installed){throw 'Installed version changed.'}
            $original=(Get-FileHash -InputStream $current -Algorithm SHA256).Hash
            $running=Get-Process -Name ScreenTime -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and $_.SessionId -eq (Get-Process -Id $PID).SessionId } | Select-Object -First 1
            if($running){
                Start-Process -FilePath $exe -ArgumentList '--quit' -WindowStyle Hidden -Wait
                if(-not $running.WaitForExit(45000)){throw 'ScreenTime is still running.'}
            }
        } finally { $current.Dispose() }
    } finally { $candidate.Dispose() }
    # Replace requires releasing the read locks. Verify the exact installed bytes under
    # a new lock and hold it through startup, including on rollback.
    $backup=$temp+'.previous'
    $replaced=$false
    try {
        [IO.File]::Replace($temp,$exe,$backup)
        $replaced=$true
        $target=[IO.File]::OpenRead($exe)
        try {
            if((Get-FileHash -InputStream $target -Algorithm SHA256).Hash -ne $expected -or (Trusted-Key $exe) -ne $key){
                throw 'Installed update failed verification.'
            }
            if($running){Start-Process -FilePath $exe -ArgumentList '--background' -WindowStyle Hidden}
        } finally { $target.Dispose() }
    } catch {
        if($replaced){[IO.File]::Replace($backup,$exe,$temp)}
        $target=[IO.File]::OpenRead($exe)
        try {
            if($running -and (Get-FileHash -InputStream $target -Algorithm SHA256).Hash -eq $original -and (Trusted-Key $exe) -eq $key){
                Start-Process -FilePath $exe -ArgumentList '--background' -WindowStyle Hidden
            }
        } finally { $target.Dispose() }
        throw
    }
    Remove-Item -LiteralPath $backup -Force
} finally {
    if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}
}
