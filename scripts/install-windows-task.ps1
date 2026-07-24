#Requires -RunAsAdministrator
param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$InstallDirectory = "$env:ProgramFiles\FileIntegrityMonitor",
    [string]$ConfigPath = "$env:ProgramData\FileIntegrityMonitor\fimconfig.json",
    [string]$TaskName = 'File Integrity Monitor'
)

$ErrorActionPreference = 'Stop'
$Project = Join-Path $ProjectRoot 'src/Fim/Fim.csproj'
$PublishDirectory = Join-Path $ProjectRoot 'publish/win-x64'

New-Item -ItemType Directory -Path $PublishDirectory -Force | Out-Null
dotnet publish $Project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
    -o $PublishDirectory

New-Item -ItemType Directory -Path $InstallDirectory -Force | Out-Null
Copy-Item (Join-Path $PublishDirectory '*') $InstallDirectory -Recurse -Force

$ConfigDirectory = Split-Path $ConfigPath -Parent
New-Item -ItemType Directory -Path $ConfigDirectory -Force | Out-Null
if (-not (Test-Path $ConfigPath)) {
    Copy-Item (Join-Path $ProjectRoot 'config/fimconfig.windows.json') $ConfigPath
    Write-Warning "Created $ConfigPath. Review targets before establishing the baseline."
}

$Executable = Join-Path $InstallDirectory 'fim.exe'
$Action = New-ScheduledTaskAction -Execute $Executable -Argument "watch --config `"$ConfigPath`""
$Trigger = New-ScheduledTaskTrigger -AtStartup
$Principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$Settings = New-ScheduledTaskSettingsSet -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable

Register-ScheduledTask -TaskName $TaskName -Action $Action -Trigger $Trigger `
    -Principal $Principal -Settings $Settings -Force | Out-Null
Disable-ScheduledTask -TaskName $TaskName | Out-Null

Write-Host "Installed executable: $Executable"
Write-Host "Configuration: $ConfigPath"
Write-Host "Next: run '$Executable init --config `"$ConfigPath`"' from a trusted system state, then enable and start the task."
