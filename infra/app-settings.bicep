// Writes app settings as existing settings plus additions, so provider configuration is never dropped.
// The caller reads the current settings; a separate module avoids a dependency cycle on the resource.
param siteName string
@secure()
param current object
@secure()
param additions object

resource app 'Microsoft.Web/sites@2024-11-01' existing = {
  name: siteName
}

resource settings 'Microsoft.Web/sites/config@2024-11-01' = {
  parent: app
  name: 'appsettings'
  properties: union(current, additions)
}
