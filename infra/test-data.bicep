targetScope = 'resourceGroup'

param siteName string
param ownerId string
var suffix = uniqueString(resourceGroup().id)
var location = 'westeurope'
@description('The test subscription cannot provision SQL in West Europe (ProvisioningDisabled, December 2026).')
param sqlLocation string = 'swedencentral'

resource app 'Microsoft.Web/sites@2024-11-01' existing = {
  name: siteName
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'alfred-test-sql-${suffix}'
  location: sqlLocation
  properties: {
    version: '12.0'
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'User'
      login: 'AlfredTestAdministrator'
      sid: ownerId
      tenantId: tenant().tenantId
      azureADOnlyAuthentication: true
    }
  }
}

resource db 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sql
  name: 'Alfred'
  location: sqlLocation
  sku: { name: 'Basic', tier: 'Basic' }
  properties: {
    maxSizeBytes: 2147483648
    requestedBackupStorageRedundancy: 'Local'
  }
}

param outboundIps array
resource firewall 'Microsoft.Sql/servers/firewallRules@2023-08-01' = [for ip in outboundIps: {
  parent: sql
  name: 'app-${replace(ip, '.', '-')}'
  properties: { startIpAddress: ip, endIpAddress: ip }
}]

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'kv-alf-t-${suffix}'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    accessPolicies: []
  }
}

resource key 'Microsoft.KeyVault/vaults/keys@2023-07-01' = {
  parent: vault
  name: 'data-protection'
  properties: {
    kty: 'RSA'
    keySize: 2048
    keyOps: ['wrapKey', 'unwrapKey']
  }
}

var wrapRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'e147488a-f6f5-4113-8e2d-b22465e65bf6')
resource wrapping 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(key.id, app.id, wrapRole)
  scope: key
  properties: {
    principalId: app.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: wrapRole
  }
}

module settings 'app-settings.bicep' = {
  name: 'test-data-app-settings'
  params: {
    siteName: siteName
    current: list(resourceId('Microsoft.Web/sites/config', siteName, 'appsettings'), '2024-11-01').properties
    additions: {
      Alfred__Database: 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;Database=${db.name};Encrypt=True;Authentication=Active Directory Managed Identity'
      Alfred__DataProtectionKey: '${vault.properties.vaultUri}keys/${key.name}'
    }
  }
  dependsOn: [wrapping, firewall]
}

output serverFqdn string = sql.properties.fullyQualifiedDomainName
output serverName string = sql.name
output keyUri string = '${vault.properties.vaultUri}keys/${key.name}'
