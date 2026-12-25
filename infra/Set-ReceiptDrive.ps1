[CmdletBinding()]
param(
    [string]$KeyPath = "$env:LOCALAPPDATA\Alfred\Drive\service-account.json",
    [string]$FolderId
)
$ErrorActionPreference = 'Stop'
$root = "$env:LOCALAPPDATA\Alfred\Drive"
New-Item -ItemType Directory -Force $root | Out-Null
if (!$FolderId) { $FolderId = (Get-Content -Raw -LiteralPath "$root\folder.txt").Trim() }
if ($FolderId -notmatch '^[A-Za-z0-9_-]{1,256}$') { throw 'Invalid folder ID.' }
$key = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $KeyPath).Path)
try { $metadata = [Text.Encoding]::UTF8.GetString($key) | ConvertFrom-Json } catch { throw 'Invalid service account file.' }
if ($metadata.type -ne 'service_account' -or !$metadata.private_key -or $metadata.client_email -notlike '*.iam.gserviceaccount.com') { throw 'Invalid service account.' }
[IO.File]::WriteAllBytes("$root\service-account.json",$key)
[IO.File]::WriteAllText("$root\folder.txt",$FolderId)
