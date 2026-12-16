param([string]$SourceDirectory = $PSScriptRoot, [switch]$EnableStartup, [switch]$EnableUpdates)
$ErrorActionPreference = 'Stop'
$source = [IO.Path]::GetFullPath($SourceDirectory)
$sourceExe = Join-Path $source 'ScreenTime.exe'
if (-not (Test-Path -LiteralPath $sourceExe)) { throw 'Build first and supply -SourceDirectory dist, or run install.ps1 from an extracted Windows release.' }
$destination = Join-Path $env:LOCALAPPDATA 'ScreenTime\app'
$installedExe = Join-Path $destination 'ScreenTime.exe'
$updater=Join-Path $PSScriptRoot 'update.ps1'
$uninstaller=Join-Path $PSScriptRoot 'uninstall.ps1'
foreach($required in @($updater,$uninstaller,($sourceExe+'.config'))){
    if(-not (Test-Path -LiteralPath $required -PathType Leaf)){throw "Missing file: $required"}
}
$locks=[Collections.Generic.List[IO.FileStream]]::new()
try {
if($EnableUpdates){
    $keys=foreach($file in @($sourceExe,$updater,$uninstaller,$PSCommandPath)){
        $locks.Add([IO.File]::OpenRead($file))
        $signature=Get-AuthenticodeSignature -LiteralPath $file
        if($signature.Status -ne 'Valid' -or -not $signature.TimeStamperCertificate){throw 'Automatic updates require a signed release.'}
        $signature.SignerCertificate.GetPublicKeyString()
    }
    if(@($keys | Select-Object -Unique).Count -ne 1){throw 'Signers differ.'}
}
# Refuse launcher-private AppData before stopping or overwriting the real app.
$probe = Start-Process -FilePath $sourceExe -ArgumentList '--check-storage' -WindowStyle Hidden -PassThru
if (-not $probe.WaitForExit(10000) -or $probe.ExitCode -ne 0) { throw 'Windows redirected the installation folder. Run this installer from a normal Windows PowerShell window opened from the Start menu, not from a packaged launcher. Existing history and installation were not changed.' }
# Ask the single-instance app to save and exit, without terminating other processes.
$stopper = Start-Process -FilePath $sourceExe -ArgumentList '--quit' -WindowStyle Hidden -PassThru
if (-not $stopper.WaitForExit(10000)) { throw 'Could not request Timetrail to exit.' }
$deadline = [DateTime]::UtcNow.AddSeconds(15)
do {
    $running = @(Get-Process -Name ScreenTime -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq (Get-Process -Id $PID).SessionId })
    if ($running.Count -eq 0) { break }
    Start-Sleep -Milliseconds 300
} while ([DateTime]::UtcNow -lt $deadline)
if ($running.Count -gt 0) { throw 'Timetrail is still running. Quit from its tray menu, then install again.' }
New-Item -ItemType Directory -Path $destination -Force | Out-Null
foreach ($name in @('ScreenTime.exe', 'ScreenTime.exe.config')) {
    $from = Join-Path $source $name
    $to = Join-Path $destination $name
    if (-not (Test-Path -LiteralPath $from)) { throw "Missing release file: $name" }
    if (-not $from.Equals($to, [StringComparison]::OrdinalIgnoreCase)) { Copy-Item -LiteralPath $from -Destination $to -Force }
}
$programs = [Environment]::GetFolderPath('Programs')
$shell = New-Object -ComObject WScript.Shell
$oldShortcut = Join-Path $programs 'ScreenTime.lnk'
if (Test-Path -LiteralPath $oldShortcut) { Remove-Item -LiteralPath $oldShortcut }
$shortcut = $shell.CreateShortcut((Join-Path $programs 'Timetrail.lnk'))
$shortcut.TargetPath = $installedExe
$shortcut.WorkingDirectory = $destination
$shortcut.Description = 'Timetrail tray activity and session history'
$shortcut.Save()
foreach($file in @($updater,$uninstaller)){Copy-Item -LiteralPath $file -Destination $destination -Force}
if($EnableUpdates){
    foreach($name in @('ScreenTime.exe','update.ps1','uninstall.ps1')){
        $file=Join-Path $destination $name
        $locks.Add([IO.File]::OpenRead($file))
        $sig=Get-AuthenticodeSignature -LiteralPath $file
        if($sig.Status -ne 'Valid' -or -not $sig.TimeStamperCertificate -or $sig.SignerCertificate.GetPublicKeyString() -ne $keys[0]){
            throw "Installed signature verification failed for $name."
        }
    }
}
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenTime'
New-Item -Path $key -Force | Out-Null
$shellPath=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$properties=@{
    DisplayName='Timetrail'
    DisplayVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($installedExe).FileVersion
    DisplayIcon=$installedExe
    InstallLocation=$destination
    UninstallString=('"'+$shellPath+'" -NoProfile -File "' + (Join-Path $destination 'uninstall.ps1') + '"')
}
foreach($entry in $properties.GetEnumerator()){Set-ItemProperty -Path $key -Name $entry.Key -Value $entry.Value}
$run='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if($EnableUpdates){
    $updateCommand='"'+$shellPath+'" -NoProfile -WindowStyle Hidden -ExecutionPolicy AllSigned -File "'+(Join-Path $destination 'update.ps1')+'"'
    if(-not (Test-Path $run)){New-Item $run | Out-Null}
    Set-ItemProperty -Path $run -Name ScreenTimeUpdate -Value $updateCommand
}else{Remove-ItemProperty -Path $run -Name ScreenTimeUpdate -ErrorAction SilentlyContinue}
$arguments = @('--background')
if ($EnableStartup) { $arguments += '--enable-startup' }
Start-Process -FilePath $installedExe -ArgumentList $arguments -WindowStyle Hidden
Write-Output "Installed and started: $installedExe"
Write-Output 'Existing history is retained in the parent ScreenTime folder.'
} finally {
    foreach($lock in $locks){$lock.Dispose()}
}
