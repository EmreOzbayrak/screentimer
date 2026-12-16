[CmdletBinding(SupportsShouldProcess=$true)]
param()
$ErrorActionPreference='Stop'
$folder=Join-Path $env:LOCALAPPDATA 'ScreenTime\app'
$exe=Join-Path $folder 'ScreenTime.exe'
if(-not $PSCmdlet.ShouldProcess($folder,'Uninstall Timetrail and retain encrypted history')){return}
if(Test-Path -LiteralPath $exe){
    $proc=Start-Process -FilePath $exe -ArgumentList '--quit' -WindowStyle Hidden -PassThru
    if(-not $proc.WaitForExit(10000)){throw 'Could not stop Timetrail.'}
    $deadline=[DateTime]::UtcNow.AddSeconds(45)
    while(Get-Process -Name ScreenTime -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }){
        if([DateTime]::UtcNow -gt $deadline){throw 'Quit Timetrail before uninstalling.'}
        Start-Sleep -Milliseconds 300
    }
}
$run='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
foreach($name in @('ScreenTime','ScreenTimeUpdate')){
    # Get-ItemPropertyValue ignores SilentlyContinue for a missing value on Windows PowerShell 5.1.
    $command=(Get-ItemProperty -Path $run -Name $name -ErrorAction SilentlyContinue).$name
    if($command -and $command.Contains($folder+'\')){Remove-ItemProperty -Path $run -Name $name}
}
foreach($link in @('Timetrail.lnk','ScreenTime.lnk')){
    $shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) $link
    if(Test-Path -LiteralPath $shortcut){Remove-Item -LiteralPath $shortcut}
}
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenTime'
if(Test-Path -LiteralPath $key){Remove-Item -LiteralPath $key}
foreach($name in @('ScreenTime.exe.config','ScreenTime.exe','update.ps1','uninstall.ps1')){
    $file=Join-Path $folder $name
    if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
}
Write-Output 'Uninstalled Timetrail. History stays in the parent folder.'
