[CmdletBinding()]
param([Parameter(Mandatory)][string]$ClientFile)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
try {
    $settings = Get-Content -Raw -LiteralPath $ClientFile | ConvertFrom-Json
    $client = $settings.web
    if (!$client.client_id -or !$client.client_secret) { throw 'Missing web client settings.' }
    $payload = @{
        client_id = [string]$client.client_id
        client_secret = [string]$client.client_secret
    } | ConvertTo-Json -Compress
    $encrypted = [Security.Cryptography.ProtectedData]::Protect(
        [Text.Encoding]::UTF8.GetBytes($payload), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
} catch {
    throw 'Could not protect Google web OAuth credentials. Select the downloaded web client JSON file.'
}
$root = Join-Path $env:LOCALAPPDATA 'Alfred\Calendar'
New-Item -ItemType Directory -Force -Path $root | Out-Null
[IO.File]::WriteAllBytes((Join-Path $root 'oauth.bin'), $encrypted)
