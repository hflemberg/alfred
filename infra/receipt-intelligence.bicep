targetScope = 'resourceGroup'

// Deploy only to rg-alfred-test after creating the test site's system identity.
param siteName string
@description('Lets the app read every imported photo and PDF in the background, and on request. Keep false until the owner turns it on.')
param analysisEnabled bool = false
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

// Merged with the current settings. Changing app settings restarts the app.
module settings 'app-settings.bicep' = {
  name: 'receipt-app-settings'
  params: {
    siteName: siteName
    current: list(resourceId('Microsoft.Web/sites/config', siteName, 'appsettings'), '2024-11-01').properties
    additions: {
      ALFRED_DOCUMENT_ENDPOINT: analyzer.properties.endpoint
      ALFRED_RECEIPT_ANALYSIS: analysisEnabled ? 'enabled' : 'disabled'
    }
  }
  dependsOn: [analyzeReceipts]
}

output endpoint string = analyzer.properties.endpoint
