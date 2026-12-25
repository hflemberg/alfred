# Creates the test SQL database and Key Vault key, applies migrations and grants the app identity data access.
# Preview by default. -Apply makes the changes. Test subscription and rg-alfred-test only.
[CmdletBinding()]
param([switch]$Apply)
$ErrorActionPreference = 'Stop'
$env:AZURE_CONFIG_DIR = "$env:LOCALAPPDATA\Alfred\AzureCLI"

function Invoke-TestCli {
    # Windows PowerShell 5.1 turns native stderr into terminating errors. Rely on the exit code instead.
    $ErrorActionPreference = 'Continue'
    $result = & az @args --only-show-errors 2>$null
    if ($LASTEXITCODE) {throw "Azure CLI failed during $($args[0]) $($args[1]) $($args[2])"}
    return $result
}

$subscription = Invoke-TestCli account show -o json | ConvertFrom-Json
if ($subscription.name -notmatch 'Visual Studio|VS Enterprise') { throw 'Expected the test developer subscription.' }
$site = 'alfred-test-' + $subscription.id.Replace('-','').Substring(0,12)
$group = 'rg-alfred-test'
$web = Invoke-TestCli webapp show -g $group -n $site -o json | ConvertFrom-Json
$owner = Invoke-TestCli ad signed-in-user show --query id -o tsv

function Get-Settings {
    $map = @{}
    foreach ($item in (Invoke-TestCli webapp config appsettings list -g $group -n $site -o json | ConvertFrom-Json)) { $map[$item.name] = $item.value }
    return $map
}
$before = Get-Settings
if (!$owner -or $before['ALFRED_OWNER_ID'] -ne $owner -or !$web.identity.principalId) { throw 'Unexpected owner or missing test identity.' }

# Include every address App Service may use for outbound calls from this plan.
$addresses = @($web.possibleOutboundIpAddresses.Split(',') | Sort-Object -Unique)
foreach ($ip in $addresses) {
    if (!$ip -or $ip -eq '0.0.0.0' -or ([ipaddress]$ip).AddressFamily -ne 'InterNetwork') {throw 'Expected individual IPv4 addresses.'}
}
# A parameter file avoids shell quoting of the address list.
$parameterFile = Join-Path ([IO.Path]::GetTempPath()) "alfred-test-data-$PID.json"
@{ '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'; contentVersion = '1.0.0.0'
   parameters = @{ siteName = @{value=$site}; ownerId = @{value=$owner}; outboundIps = @{value=$addresses} } } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $parameterFile -Encoding ascii
try {
    $parameters = @('-g',$group,'--name','test-data','--template-file',"$PSScriptRoot/test-data.bicep",'--parameters',"@$parameterFile")
    $changes = Invoke-TestCli deployment group what-if @parameters --result-format ResourceIdOnly --no-pretty-print --query 'changes[].changeType' -o tsv
    $changes | Group-Object | Select-Object Name,Count
    if ($changes -contains 'Delete') {throw 'Unexpected delete operation.'}
    if (!$Apply) { return }
    $outputs = Invoke-TestCli deployment group create @parameters --query properties.outputs -o json | ConvertFrom-Json
} finally { Remove-Item -LiteralPath $parameterFile -ErrorAction SilentlyContinue }

$after = Get-Settings
$lost = @($before.Keys | Where-Object { !$after.ContainsKey($_) -or ($_ -notlike 'Alfred__*' -and $after[$_] -cne $before[$_]) })
if ($lost.Count) { throw "Existing app settings changed: $($lost -join ', ')" }
Write-Output "App settings preserved: $($before.Count) before, $($after.Count) after."

$server = $outputs.serverName.value
$clientId = Invoke-TestCli ad sp show --id $web.identity.principalId --query appId -o tsv
$rule = 'deployment-operator'
$repo = Split-Path $PSScriptRoot
function Invoke-Migration {
    $ErrorActionPreference = 'Continue'
    $output = & dotnet run --project "$repo/src/Alfred.Draft" -c Release -- --migrate true --runtime-user $site --runtime-client-id $clientId 2>&1
    return @{ ok = ($LASTEXITCODE -eq 0); text = ($output | Out-String) }
}
try {
    $env:ALFRED_SQL_TOKEN = Invoke-TestCli account get-access-token --resource https://database.windows.net/ --query accessToken -o tsv
    $env:Alfred__Database = "Server=tcp:$($outputs.serverFqdn.value),1433;Database=Alfred;Encrypt=True;Connect Timeout=60"
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        $result = Invoke-Migration
        if ($result.ok) { break }
        # SQL reports the refused client address, so no external lookup is needed.
        if ($result.text -match "Client with IP address '(\d{1,3}(\.\d{1,3}){3})'") {
            Invoke-TestCli sql server firewall-rule create -g $group -s $server -n $rule --start-ip-address $Matches[1] --end-ip-address $Matches[1] -o none
            Start-Sleep -Seconds 30
        } else { Write-Output $result.text; throw 'Migration failed.' }
    }
    if (!$result.ok) { throw 'Migration failed after retries.' }
    Write-Output 'Migrations applied and runtime user ready.'
} finally {
    Remove-Item Env:ALFRED_SQL_TOKEN, Env:Alfred__Database -ErrorAction SilentlyContinue
    if (Invoke-TestCli sql server firewall-rule list -g $group -s $server --query "[?name=='$rule'].name" -o tsv) {
        Invoke-TestCli sql server firewall-rule delete -g $group -s $server -n $rule -o none
    }
}
