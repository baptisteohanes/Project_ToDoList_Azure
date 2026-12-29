// App registration that lets people sign in with a Microsoft account.
// Deployed once by hand, because it needs directory permissions that the pipeline does not have. See the README.
targetScope = 'resourceGroup'

@description('Address of the site: the siteUrl output of main.bicep.')
param siteUrl string

@description('Name shown to people when they sign in.')
param displayName string = 'To Do'

var uniqueName = 'todo-${uniqueString(resourceGroup().id)}'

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
