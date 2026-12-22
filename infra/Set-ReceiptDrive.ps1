[CmdletBinding()]
param(
    [string]$KeyPath = "$env:LOCALAPPDATA\Alfred\Drive\service-account.json",
    [string]$FolderId,
    [switch]$PublishTest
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
if (!$PublishTest) { return }
$env:AZURE_CONFIG_DIR="$env:LOCALAPPDATA\Alfred\AzureCLI"
$sub = [guid](az account show --query id -o tsv)
$site = 'alfred-test-' + $sub.ToString('N').Substring(0,12)
$base = "https://management.azure.com/subscriptions/$sub/resourceGroups/rg-alfred-test/providers/Microsoft.Web/sites/$site/config"
$header = @{ Authorization = 'Bearer ' + (az account get-access-token --query accessToken -o tsv) }
try {
    $auth = Invoke-RestMethod "$base/authsettingsV2/list?api-version=2024-11-01" -Headers $header
    $app = Invoke-RestMethod "$base/appsettings/list?api-version=2024-11-01" -Headers $header -Method Post
    $ids = $auth.properties.identityProviders.azureActiveDirectory.validation.defaultAuthorizationPolicy.allowedPrincipals.identities
    if (!$auth.properties.platform.enabled -or !$auth.properties.globalValidation.requireAuthentication -or
        $ids.Count -ne 1 -or $ids -notcontains $app.properties.ALFRED_OWNER_ID) { throw 'Owner access mismatch' }
    $app.properties | Add-Member -Force NoteProperty ALFRED_DRIVE_FOLDER $FolderId
    $app.properties | Add-Member -Force NoteProperty ALFRED_DRIVE_KEY_BASE64 ([Convert]::ToBase64String($key))
    $body = @{properties=$app.properties} | ConvertTo-Json -Depth 5 -Compress
    Invoke-RestMethod "$base/appsettings?api-version=2024-11-01" -Method Put -ContentType 'application/json' -Headers $header -Body $body | Out-Null
} catch { throw 'Could not configure protected test app. Check authentication and App Service permissions.' }
