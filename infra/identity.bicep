// App registration that lets people sign in with a Microsoft account.
// Deployed once by hand, after main.bicep, because it needs directory permissions that the pipeline does not have. See the README.
targetScope = 'resourceGroup'

@description('Name shown to people when they sign in, before the environment.')
param displayName string = 'To Do'

@description('Environment added to the name, such as "To Do (Dev)". Same value as the APP_ENVIRONMENT variable of the GitHub environment.')
@minLength(1)
param appEnvironment string

@description('Custom domain of the site, if any. Same value as the CUSTOM_DOMAIN variable of the GitHub environment.')
param customDomain string = ''

var suffix = uniqueString(resourceGroup().id)
var fullDisplayName = '${displayName} (${appEnvironment})'
// Identifies the registration: keep it unchanged, so that a deployment updates the existing one instead of creating another.
var uniqueName = 'todo-${suffix}'

// Same name as in main.bicep.
resource site 'Microsoft.Web/staticSites@2024-04-01' existing = {
  name: 'stapp-todo-${suffix}'
}

var siteUrls = concat(
  ['https://${site.properties.defaultHostname}'],
  empty(customDomain) ? [] : ['https://${toLower(customDomain)}']
)

module registration 'modules/app-registration.bicep' = {
  name: 'app-registration'
  params: {
    uniqueName: uniqueName
    displayName: fullDisplayName
    siteUrls: siteUrls
  }
}

// The identifier URI contains the client id, which is only known once the application exists.
module identifier 'modules/app-registration.bicep' = {
  name: 'app-registration-identifier'
  params: {
    uniqueName: uniqueName
    displayName: fullDisplayName
    siteUrls: siteUrls
    identifierUris: ['api://${registration.outputs.clientId}']
  }
}

output clientId string = identifier.outputs.clientId
