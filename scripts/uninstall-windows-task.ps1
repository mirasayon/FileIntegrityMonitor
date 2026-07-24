#Requires -RunAsAdministrator
param(
    [string]$InstallDirectory = "$env:ProgramFiles\FileIntegrityMonitor",
    [string]$TaskName = 'File Integrity Monitor'
)

$ErrorActionPreference = 'Stop'
Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
Remove-Item $InstallDirectory -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Scheduled task and executable removed. Configuration/state under ProgramData were preserved.'
