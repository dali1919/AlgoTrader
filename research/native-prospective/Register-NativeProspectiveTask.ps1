# Installs an interactive task for the current user. The user's machine must be on and signed in.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$CampaignDirectory)
$ErrorActionPreference = 'Stop'
$campaign = (Resolve-Path $CampaignDirectory).Path
$script = Join-Path $PSScriptRoot 'Invoke-NativeProspective.ps1'
$arguments = '-NoProfile -File "' + $script + '" -CampaignDirectory "' + $campaign + '" -StartHost'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $arguments
$trigger = New-ScheduledTaskTrigger -Daily -At '09:00'
$principal = New-ScheduledTaskPrincipal -UserId ([System.Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 45)
Register-ScheduledTask -TaskName 'AlgoTrader-NativeProspective-Short-v1' -Action $action -Trigger $trigger -Principal $principal -Settings $settings
