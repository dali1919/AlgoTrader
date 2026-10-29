# Run on the machine hosting the isolated native installation, daily at09:00 Europe/Paris.
# Credentials are inherited from the current user's environment; never put them in task arguments.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$CampaignDirectory,
    [string]$Url = 'http://127.0.0.1:5107',
    [switch]$StartHost
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$campaign = (Resolve-Path $CampaignDirectory).Path
$runner = Join-Path $PSScriptRoot 'Runner/bin/Release/net8.0/NativeProspective.Runner.dll'
$hostDll = Join-Path $repo 'src/AlgoTrader.Host/bin/Release/net8.0/AlgoTrader.Host.dll'
$ledger = Join-Path $campaign 'prospective.db'
$evidence = Join-Path $campaign 'monitoring'
New-Item -ItemType Directory -Path $evidence -Force | Out-Null
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ')
$snapshot = Join-Path $evidence "$stamp-snapshot.json"
$report = Join-Path $evidence "$stamp-report.json"
$hostProcess = $null
$taskFailure = $null
if (-not $env:ALGOTRADER_ADMIN_TOKEN -or -not $env:ALPACA_API_KEY_ID -or -not $env:ALPACA_API_SECRET_KEY) {
    throw 'Set the native admin token and Alpaca credentials in the task user environment.'
}
if (-not (Test-Path $runner) -or -not (Test-Path $hostDll)) {
    throw 'Build the Release native host and research runner from the reviewed PR before scheduling.'
}
try {
    if ($StartHost) {
        $env:DOTNET_PROCESSOR_COUNT = '4'
        $env:ASPNETCORE_ENVIRONMENT = 'Production'
        $hostArguments = @(('"' + $hostDll + '"'), '--contentRoot', ('"' + $campaign + '"'), '--urls', $Url)
        $hostProcess = Start-Process dotnet -ArgumentList $hostArguments -WorkingDirectory $campaign -PassThru `
            -RedirectStandardOutput (Join-Path $evidence "$stamp-host.log") `
            -RedirectStandardError (Join-Path $evidence "$stamp-host-error.log")
        $ready = $false
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            if ($hostProcess.HasExited) { throw 'Native host exited before readiness.' }
            try {
                Invoke-RestMethod "$Url/health/ready" -TimeoutSec 2 | Out-Null
                $ready = $true
                break
            } catch { Start-Sleep -Milliseconds 500 }
        }
        if (-not $ready) { throw 'Native host did not become ready.' }
    }
    & dotnet $runner tick $Url $ledger $snapshot
    if ($LASTEXITCODE -ne 0) { throw 'Native collection/issuance failed; inspect schedule and host logs.' }
} catch {
    $taskFailure = $_
} finally {
    if (-not (Test-Path $snapshot)) {
        & dotnet $runner export $ledger $snapshot
        if ($LASTEXITCODE -ne 0) { throw 'Cannot export the immutable campaign state.' }
    }
    if ($hostProcess -and -not $hostProcess.HasExited) {
        Stop-Process -Id $hostProcess.Id
        $hostProcess.WaitForExit()
    }
}
& python (Join-Path $repo 'scripts/analyze-native-prospective.py') $snapshot $report
if ($LASTEXITCODE -ne 0) { throw 'Prospective audit failed.' }
if ($taskFailure) { throw $taskFailure }
