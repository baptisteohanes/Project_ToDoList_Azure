// App registration that lets people sign in with a Microsoft account.
// Deployed once by hand, after main.bicep, because it needs directory permissions that the pipeline does not have. See the README.
targetScope = 'resourceGroup'

@description('Name shown to people when they sign in.')
param displayName string = 'To Do'

var suffix = uniqueString(resourceGroup().id)
var uniqueName = 'todo-${suffix}'

// Same name as in main.bicep.
resource site 'Microsoft.Web/staticSites@2024-04-01' existing = {
  name: 'stapp-todo-${suffix}'
}

var siteUrl = 'https://${site.properties.defaultHostname}'

module registration 'modules/app-registration.bicep' = {
  name: 'app-registration'
  params: {
    uniqueName: uniqueName
    displayName: displayName
    siteUrl: siteUrl
  }
}

// The identifier URI contains the client id, which is only known once the application exists.
module identifier 'modules/app-registration.bicep' = {
  name: 'app-registration-identifier'
  params: {
    uniqueName: uniqueName
    displayName: displayName
    siteUrl: siteUrl
    identifierUris: ['api://${registration.outputs.clientId}']
  }
}

output clientId string = identifier.outputs.clientId
