[CmdletBinding(DefaultParameterSetName='Preview')]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(ParameterSetName='Prepare')][switch]$Prepare,
    [Parameter(ParameterSetName='Deploy')][switch]$Deploy
)
$ErrorActionPreference = 'Stop'
if (!$env:AZURE_CONFIG_DIR) { $env:AZURE_CONFIG_DIR = "$env:LOCALAPPDATA\Alfred\AzureCLI" }

function Invoke-AzureCli {
    & az @args --only-show-errors
    if ($LASTEXITCODE) { throw "Azure CLI failed ($($args[0]) $($args[1]))" }
}

$subscription = Invoke-AzureCli account show -o json | ConvertFrom-Json
if ($subscription.id -ne "$SubscriptionId" -or $subscription.user.type -ne 'user') {
    throw 'Select the intended test subscription in the isolated Azure CLI profile first.'
}
$owner = [guid](Invoke-AzureCli ad signed-in-user show --query id -o tsv)
$group = 'rg-alfred-test'
$name = 'alfred-test-' + $SubscriptionId.ToString('N').Substring(0,12)
$uri = "https://$name.azurewebsites.net"
$callback = "$uri/.auth/login/aad/callback"
$template = Join-Path $PSScriptRoot 'test.bicep'
$zip = Join-Path $PSScriptRoot '../artifacts/alfred-draft.zip'
if ($Deploy -and !(Test-Path -LiteralPath $zip)) { throw 'Build the draft zip first.' }

$apps = @(Invoke-AzureCli ad app list --display-name $name --query '[].appId' -o tsv)
if (!$apps.Count -and $Prepare) {
    $id = Invoke-AzureCli ad app create --display-name $name --sign-in-audience AzureADMyOrg --web-redirect-uris $callback --enable-id-token-issuance true --query appId -o tsv
    $apps = @($id)
}
if ($apps.Count -ne 1) { throw 'Expected one test registration. Run -Prepare for initial setup.' }
$id = [guid]$apps[0]
$registration = Invoke-AzureCli ad app show --id $id -o json | ConvertFrom-Json
if ($registration.signInAudience -ne 'AzureADMyOrg' -or
    $registration.web.redirectUris.Count -ne 1 -or $registration.web.redirectUris -notcontains $callback -or
    !$registration.web.implicitGrantSettings.enableIdTokenIssuance) { throw 'Review the test Entra registration.' }
if ($Prepare) {
    $sp = Invoke-AzureCli ad sp list --filter "appId eq '$id'" --query '[].id' -o tsv
    if (!$sp) { Invoke-AzureCli ad sp create --id $id -o none }
    if ((Invoke-AzureCli group exists -n $group) -eq 'false') {
        Invoke-AzureCli group create -n $group -l westeurope -o none
    }
}
$parameters = @('--resource-group',$group,'--template-file',$template,'--parameters',"siteName=$name","clientId=$id","ownerId=$owner")
$existing = Invoke-AzureCli webapp list -g $group --query "[?name=='$name'].name" -o tsv
if (!$existing) { $parameters += 'preserveSettings=false' }
if (!$Deploy) {
    Invoke-AzureCli deployment group what-if @parameters --result-format ResourceIdOnly
    return
}
# Avoid unnecessary infrastructure changes during application releases.
# Existing deployments are ZIP-only and must pass the same owner check below.
if (!$existing) {
    Invoke-AzureCli deployment group create @parameters -o none
}
$endpoint = "https://management.azure.com/subscriptions/$SubscriptionId/resourceGroups/$group/providers/Microsoft.Web/sites/$name/config/authsettingsV2/list?api-version=2024-11-01"
$config = (Invoke-AzureCli rest --url $endpoint -o json | ConvertFrom-Json).properties
$aad = $config.identityProviders.azureActiveDirectory
$allowed = $aad.validation.defaultAuthorizationPolicy.allowedPrincipals.identities
if (!$config.platform.enabled -or !$config.globalValidation.requireAuthentication -or
    !$aad.enabled -or $aad.registration.clientId -ne "$id" -or $allowed.Count -ne 1 -or
    $allowed -notcontains "$owner") { throw 'Owner-only authentication check failed.' }
# Alfred does not start without a database, so the app settings must have it before the new build goes out.
$settings = @(Invoke-AzureCli webapp config appsettings list -g $group -n $name --query '[].name' -o tsv)
if ($settings -notcontains 'Alfred__Database') {
    throw 'The site has no database setting. Run ./infra/Deploy-TestData.ps1 -Apply first, then deploy again.'
}
Invoke-AzureCli webapp deploy -g $group -n $name --type zip --src-path $zip -o none
Write-Output $uri
