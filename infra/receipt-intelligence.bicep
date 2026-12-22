targetScope = 'resourceGroup'

// Deploy only to rg-alfred-test after creating the test site's system identity.
param siteName string
var accountName = 'alfred-receipts-test-${uniqueString(resourceGroup().id)}'
var userRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'a97b65f3-24c7-4388-baec-2e87135dc908')

resource site 'Microsoft.Web/sites@2024-11-01' existing = {
  name: siteName
}

resource analyzer 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: accountName
  location: 'westeurope'
  kind: 'FormRecognizer'
  sku: {
    name: 'F0'
  }
  properties: {
    customSubDomainName: accountName
    disableLocalAuth: true
  }
}

resource analyzeReceipts 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: analyzer
  name: guid(analyzer.id, site.id, userRole)
  properties: {
    principalId: site.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: userRole
  }
}

output endpoint string = analyzer.properties.endpoint
