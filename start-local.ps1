# Runs Alfred on this PC with synthetic data: https://localhost:7443
#   .\start-local.ps1               start in this window (Ctrl+C stops)
#   .\start-local.ps1 -Background   start hidden and return
#   .\start-local.ps1 -Reset        start with fresh synthetic data
#   .\start-local.ps1 -Stop         stop a running instance
#   .\start-local.ps1 -Real         show the local copy of real data made by .\Copy-RealData.ps1 (add -Background to detach)
#   .\start-local.ps1 -Calendar     enable Google Calendar OAuth with the locally configured web client
# Needs the .NET 10 SDK and SQL Server LocalDB. Optional provider access is described in docs/preview.md.
param([switch]$Background, [switch]$Reset, [switch]$Stop, [switch]$Real, [switch]$Calendar)
$ErrorActionPreference = 'Stop'
if ($Real -and $Reset) { throw 'Refresh real data with .\Copy-RealData.ps1. -Reset is for the synthetic data only.' }
$url = 'https://localhost:7443'
$out = Join-Path $PSScriptRoot 'src\artifacts\run-local'

function Stop-Alfred {
    Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" |
        Where-Object { $_.CommandLine -like "*$out\Alfred.Local.dll*" } |
        ForEach-Object {
            Stop-Process -Id $_.ProcessId -Force -Confirm:$false
            # The build overwrites the files, so wait until they are released.
            Wait-Process -Id $_.ProcessId -Timeout 30 -ErrorAction SilentlyContinue
        }
}

Stop-Alfred
if ($Stop) { return }
if ($env:WEBSITE_SITE_NAME) { throw 'This script is only for a developer PC.' }

dotnet dev-certs https --check --trust | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Warning ('The local HTTPS certificate is not trusted, so the browser warns about the page. ' +
        'Choose Yes in the Windows dialog. If you see none, run: dotnet dev-certs https --trust')
    # The dialog can stay hidden behind other windows, so nothing here waits for it.
    $asking = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" |
        Where-Object { $_.CommandLine -like '*dev-certs https --trust*' }
    if (-not $asking) { Start-Process dotnet -ArgumentList 'dev-certs', 'https', '--trust' -WindowStyle Minimized }
}
sqllocaldb start MSSQLLocalDB | Out-Null
dotnet publish (Join-Path $PSScriptRoot 'src\Alfred.Local') -c Release -o $out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

if (Get-NetTCPConnection -State Listen -LocalPort 7443 -ErrorAction SilentlyContinue) {
    throw 'Another program already listens on port 7443.'
}
$arguments = @()
if ($Reset) { $arguments += '--reset' }
if ($Calendar) { $arguments += '--calendar' }
if ($Real) {
    $arguments += '--real'
    if (-not (Test-Path "$env:APPDATA\gcloud\application_default_credentials.json")) {
        Write-Warning 'No Google sign-in for this PC, so receipt pictures are unavailable. See docs/preview.md.'
    }
}
if (-not $Background) {
    Write-Host "Open $url"
    & dotnet "$out\Alfred.Local.dll" @arguments
    return
}
# A hidden cmd writes the output to the log files. Redirecting with Start-Process itself would hand this window's
# handles to the app, so a tool that runs the script would wait for the app to stop.
$line = "/d /s /c `"dotnet `"$out\Alfred.Local.dll`" $arguments > `"$out\alfred.log`" 2> `"$out\alfred.err.log`"`""
$process = Start-Process cmd.exe -ArgumentList $line -WindowStyle Hidden -PassThru
# The first start creates the database, which takes a while.
foreach ($attempt in 1..90) {
    Start-Sleep -Seconds 1
    if ($process.HasExited) { throw "Alfred stopped. See $out\alfred.err.log" }
    # -k: the app answers even when the certificate has not been trusted.
    if ((curl.exe -sk -o NUL -w '%{http_code}' --max-time 5 "$url/") -eq '200') {
        Write-Host "Alfred runs on $url (process $((Get-NetTCPConnection -State Listen -LocalPort 7443)[0].OwningProcess)). Stop with .\start-local.ps1 -Stop"
        return
    }
}
throw "Alfred did not answer on $url. See $out\alfred.log"
