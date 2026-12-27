[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [switch]$Apply,
    [switch]$DeployModel,
    [switch]$ConfigureApp,
    [string]$ModelName = 'gpt-oss-120b',
    [string]$ModelVersion = '4',
    [ValidateSet('OpenAI','OpenAI-OSS')][string]$ModelFormat = 'OpenAI-OSS',
    [ValidateSet('GlobalStandard','DataZoneStandard','Standard')][string]$DeploymentType = 'GlobalStandard'
)
$ErrorActionPreference = 'Stop'
if (!$env:AZURE_CONFIG_DIR) { $env:AZURE_CONFIG_DIR = "$env:LOCALAPPDATA\Alfred\AzureCLI" }

function Invoke-AzureCli {
    & az @args --only-show-errors
    if ($LASTEXITCODE) { throw "Azure CLI failed ($($args[0]) $($args[1]))" }
}

if ($ConfigureApp -and !$DeployModel) { throw 'The app can only be configured together with -DeployModel.' }
$subscription = Invoke-AzureCli account show -o json | ConvertFrom-Json
if ($subscription.id -ne "$SubscriptionId" -or $subscription.user.type -ne 'user') {
    throw 'Select the intended test subscription in the isolated Azure CLI profile first.'
}
$owner = [guid](Invoke-AzureCli ad signed-in-user show --query id -o tsv)
$group = 'rg-alfred-test'
$name = 'alfred-test-' + $SubscriptionId.ToString('N').Substring(0,12)
$site = Invoke-AzureCli webapp list -g $group --query "[?name=='$name'].name" -o tsv
$parameters = @('--resource-group',$group,'--name','alfred-assistant','--template-file',(Join-Path $PSScriptRoot 'assistant.bicep'),
    '--parameters',"ownerPrincipalId=$owner","siteName=$site","deployModel=$("$DeployModel".ToLower())",
    "configureApp=$("$ConfigureApp".ToLower())","modelName=$ModelName","modelVersion=$ModelVersion","modelFormat=$ModelFormat","deploymentType=$DeploymentType")
if (!$Apply) {
    Invoke-AzureCli deployment group what-if @parameters --result-format ResourceIdOnly
    return
}
$outputs = Invoke-AzureCli deployment group create @parameters --query properties.outputs -o json | ConvertFrom-Json
if ($outputs.deployment.value) {
    # The local app reads this. It holds an address and a name, no secret.
    $folder = "$env:LOCALAPPDATA\Alfred\Local"
    New-Item -ItemType Directory -Force $folder | Out-Null
    @{ endpoint = $outputs.endpoint.value; deployment = $outputs.deployment.value } | ConvertTo-Json |
        Out-File -Encoding utf8 (Join-Path $folder 'foundry.json')
}
Write-Output $outputs.endpoint.value
