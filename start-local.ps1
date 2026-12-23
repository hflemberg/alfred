# Runs Alfred on this PC with synthetic data: https://localhost:7443
#   .\start-local.ps1               start in this window (Ctrl+C stops)
#   .\start-local.ps1 -Background   start hidden and return
#   .\start-local.ps1 -Reset        start with fresh synthetic data
#   .\start-local.ps1 -Stop         stop a running instance
# Needs the .NET 10 SDK and SQL Server LocalDB. Uses no Azure, bank or Google account.
param([switch]$Background, [switch]$Reset, [switch]$Stop)
$ErrorActionPreference = 'Stop'
$url = 'https://localhost:7443'
$out = Join-Path $PSScriptRoot 'src\artifacts\run-local'

function Stop-Alfred {
    Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" |
        Where-Object { $_.CommandLine -like "*$out\Alfred.Local.dll*" } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -Confirm:$false }
}

Stop-Alfred
if ($Stop) { return }
if ($env:WEBSITE_SITE_NAME) { throw 'This script is only for a developer PC.' }

dotnet dev-certs https --check --trust | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Windows asks whether to trust the local HTTPS certificate. Choose Yes.'
    dotnet dev-certs https --trust
    if ($LASTEXITCODE -ne 0) { Write-Warning 'The certificate is not trusted, so the browser will warn about the page.' }
}
sqllocaldb start MSSQLLocalDB | Out-Null
dotnet publish (Join-Path $PSScriptRoot 'src\Alfred.Local') -c Release -o $out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$arguments = @("`"$out\Alfred.Local.dll`"")
if ($Reset) { $arguments += '--reset' }
if (-not $Background) {
    Write-Host "Open $url"
    & dotnet "$out\Alfred.Local.dll" @($arguments | Select-Object -Skip 1)
    return
}
$process = Start-Process dotnet -ArgumentList $arguments -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput "$out\alfred.log" -RedirectStandardError "$out\alfred.err.log"
# The first start creates the database, which takes a while.
foreach ($attempt in 1..90) {
    Start-Sleep -Seconds 1
    if ($process.HasExited) { throw "Alfred stopped. See $out\alfred.err.log" }
    # -k: the app answers even when the certificate has not been trusted.
    if ((curl.exe -sk -o NUL -w '%{http_code}' --max-time 5 "$url/") -eq '200') {
        Write-Host "Alfred runs on $url (process $($process.Id)). Stop with .\start-local.ps1 -Stop"
        return
    }
}
throw "Alfred did not answer on $url. See $out\alfred.log"
