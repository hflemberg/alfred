targetScope = 'resourceGroup'

// Alfred's chat model in Azure AI Foundry. Deploy only to rg-alfred-test, with Deploy-Assistant.ps1.
@description('The test site whose identity may call the model. Empty for none.')
param siteName string = ''
@description('The owner, who calls the model from the local app with their own sign-in.')
param ownerPrincipalId string
param location string = 'swedencentral'
@description('Adds the model deployment. It needs quota for the deployment type in the region.')
param deployModel bool = false
param modelName string = 'gpt-oss-120b'
param modelVersion string = '4'
@description('The publisher group of the model: OpenAI-OSS for gpt-oss, OpenAI for GPT models.')
@allowed(['OpenAI', 'OpenAI-OSS'])
param modelFormat string = 'OpenAI-OSS'
@description('Paid per use. The owner allows Global types, which may process the questions anywhere.')
@allowed(['GlobalStandard', 'DataZoneStandard', 'Standard'])
param deploymentType string = 'GlobalStandard'
@description('Thousands of tokens per minute.')
param capacity int = 50
@description('Monthly budget for the account, in the billing currency. The subscription owners get a mail at 50 and 100 percent.')
param budgetAmount int = 75
param budgetStart string = '2026-12-01'
@description('Writes the two app settings. Changing app settings restarts the app.')
param configureApp bool = false

var accountName = 'alfred-ai-test-${uniqueString(resourceGroup().id)}'
var endpointUrl = 'https://${accountName}.openai.azure.com/'
var openAIUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd')

resource site 'Microsoft.Web/sites@2024-11-01' existing = if (!empty(siteName)) {
  name: siteName
}

// Entra ID only: there is no key to leak.
resource account 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: accountName
  location: location
  kind: 'AIServices'
  sku: {
    name: 'S0'
  }
  properties: {
    customSubDomainName: accountName
    disableLocalAuth: true
    // Required when an existing account is updated.
    publicNetworkAccess: 'Enabled'
  }
}

resource model 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = if (deployModel) {
  parent: account
  name: modelName
  sku: {
    name: deploymentType
    capacity: capacity
  }
  properties: {
    model: {
      format: modelFormat
      name: modelName
      version: modelVersion
    }
    versionUpgradeOption: 'OnceCurrentVersionExpired'
  }
}

resource ownerCalls 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: account
  name: guid(account.id, ownerPrincipalId, openAIUser)
  properties: {
    principalId: ownerPrincipalId
    principalType: 'User'
    roleDefinitionId: openAIUser
  }
}

resource siteCalls 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(siteName)) {
  scope: account
  name: guid(account.id, resourceId('Microsoft.Web/sites', siteName), openAIUser)
  properties: {
    principalId: site.?identity.principalId ?? ''
    principalType: 'ServicePrincipal'
    roleDefinitionId: openAIUser
  }
}

// A warning, not a limit: it stops nothing.
resource budget 'Microsoft.Consumption/budgets@2023-11-01' = {
  name: 'alfred-assistant'
  properties: {
    category: 'Cost'
    amount: budgetAmount
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: budgetStart
      endDate: '2031-12-31'
    }
    filter: {
      dimensions: {
        name: 'ResourceId'
        operator: 'In'
        values: [account.id]
      }
    }
    notifications: {
      half: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 50
        contactEmails: []
        contactRoles: ['Owner']
      }
      full: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        contactEmails: []
        contactRoles: ['Owner']
      }
    }
  }
}

// Merged with the current settings.
module settings 'app-settings.bicep' = if (configureApp && deployModel && !empty(siteName)) {
  name: 'assistant-app-settings'
  params: {
    siteName: siteName
    current: list(resourceId('Microsoft.Web/sites/config', siteName, 'appsettings'), '2024-11-01').properties
    additions: {
      ALFRED_FOUNDRY_ENDPOINT: endpointUrl
      ALFRED_FOUNDRY_DEPLOYMENT: modelName
    }
  }
  dependsOn: [model, siteCalls]
}

output endpoint string = endpointUrl
output deployment string = deployModel ? modelName : ''
