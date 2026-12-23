# Copies the data in Azure Test into the local database AlfredReal. Run .\start-local.ps1 -Real afterwards.
# Azure Test is only read. Bank sessions and keys are not copied. Changes made in the local copy are overwritten.
# Needs the Azure sign-in used for deployment. It adds a firewall rule for this PC and removes it again.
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
$group = 'rg-alfred-test'
$server = Invoke-TestCli sql server list -g $group --query "[0].{name:name,fqdn:fullyQualifiedDomainName}" -o json | ConvertFrom-Json
if (!$server.name) { throw 'No test SQL server.' }

# The deployed app's receipt folder and the account it reads it as. Neither is a secret or a key, and both stay
# outside the checkout. The local app reads Drive with them.
$site = 'alfred-test-' + $subscription.id.Replace('-','').Substring(0,12)
$drive = @(Invoke-TestCli webapp config appsettings list -g $group -n $site --query "[?name=='ALFRED_DRIVE_FOLDER' || name=='ALFRED_DRIVE_SERVICE_ACCOUNT'].{name:name,value:value}" -o json | ConvertFrom-Json | ForEach-Object { $_ })
$folder = ($drive | Where-Object name -eq 'ALFRED_DRIVE_FOLDER').value
$account = ($drive | Where-Object name -eq 'ALFRED_DRIVE_SERVICE_ACCOUNT').value
if ($folder -and $account) {
    $settings = "$env:LOCALAPPDATA\Alfred\Local\drive.json"
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    [IO.File]::WriteAllText($settings, (@{ folder = $folder; account = $account } | ConvertTo-Json))
}

$out = Join-Path $PSScriptRoot 'src\artifacts\copy-real'
sqllocaldb start MSSQLLocalDB | Out-Null
dotnet publish (Join-Path $PSScriptRoot 'src\Alfred.Local') -c Release -o $out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$rule = "local-copy-$($env:COMPUTERNAME.ToLowerInvariant())"
$source = "Server=tcp:$($server.fqdn),1433;Database=Alfred;Encrypt=True;Connect Timeout=60"
function Invoke-Copy {
    $ErrorActionPreference = 'Continue'
    $output = & dotnet "$out\Alfred.Local.dll" --copy $source 2>&1
    return @{ ok = ($LASTEXITCODE -eq 0); text = ($output | Out-String) }
}
try {
    $env:ALFRED_SQL_TOKEN = Invoke-TestCli account get-access-token --resource https://database.windows.net/ --query accessToken -o tsv
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        $result = Invoke-Copy
        if ($result.ok) { break }
        # SQL reports the refused client address, so no external lookup is needed.
        if ($result.text -match "Client with IP address '(\d{1,3}(\.\d{1,3}){3})'") {
            Invoke-TestCli sql server firewall-rule create -g $group -s $server.name -n $rule --start-ip-address $Matches[1] --end-ip-address $Matches[1] -o none
            Start-Sleep -Seconds 30
        } else { Write-Output $result.text; throw 'The copy failed. The previous copy is unchanged.' }
    }
    if (!$result.ok) { throw 'The copy failed after retries. The previous copy is unchanged.' }
    Write-Output 'Rows copied per table:'
    Write-Output $result.text.Trim()
} finally {
    Remove-Item Env:ALFRED_SQL_TOKEN -ErrorAction SilentlyContinue
    if (Invoke-TestCli sql server firewall-rule list -g $group -s $server.name --query "[?name=='$rule'].name" -o tsv) {
        Invoke-TestCli sql server firewall-rule delete -g $group -s $server.name -n $rule -o none
    }
    if (Invoke-TestCli sql server firewall-rule list -g $group -s $server.name --query "[?name=='$rule'].name" -o tsv) {
        Write-Warning "The firewall rule $rule is still there. Remove it in the Azure portal."
    } else { Write-Output 'No firewall rule for this PC remains.' }
}
