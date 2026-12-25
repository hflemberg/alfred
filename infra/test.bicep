@description('Globally unique test host')
param siteName string
param clientId string
param ownerId string

var location = 'westeurope'
@description('Keep existing app settings on infrastructure updates. Disable only for the first deployment.')
param preserveSettings bool = true
resource plan 'Microsoft.Web/serverfarms@2024-11-01' = {
  name: 'asp-alfred-test'
  location: location
  kind: 'linux'
  sku: { name: 'B1' }
  properties: { reserved: true }
}

resource app 'Microsoft.Web/sites@2024-11-01' = {
  name: siteName
  location: location
  kind: 'app,linux'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      minTlsVersion: '1.2'
      scmMinTlsVersion: '1.2'
      ftpsState: 'Disabled'
    }
  }
  resource auth 'config@2024-11-01' = {
    name: 'authsettingsV2'
    properties: {
      platform: { enabled: true }
      globalValidation: {
        requireAuthentication: true
        unauthenticatedClientAction: 'RedirectToLoginPage'
        redirectToProvider: 'azureactivedirectory'
      }
      identityProviders: {
        azureActiveDirectory: {
          enabled: true
          registration: {
            clientId: clientId
            openIdIssuer: '${environment().authentication.loginEndpoint}${tenant().tenantId}/v2.0'
          }
          validation: {
            allowedAudiences: [clientId]
            defaultAuthorizationPolicy: {
              allowedPrincipals: { identities: [ownerId] }
            }
          }
        }
      }
      login: { tokenStore: { enabled: false } }
    }
  }
}

module settings 'app-settings.bicep' = {
  name: 'test-app-settings'
  params: {
    siteName: siteName
    current: preserveSettings ? list(resourceId('Microsoft.Web/sites/config', siteName, 'appsettings'), '2024-11-01').properties : {}
    additions: { ALFRED_OWNER_ID: ownerId }
  }
  dependsOn: [app]
}

resource ftpPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  name: 'ftp'
  parent: app
  properties: { allow: false }
}
resource scmPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  name: 'scm'
  parent: app
  properties: { allow: false }
}
