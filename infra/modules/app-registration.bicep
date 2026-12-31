extension microsoftGraphV1

param uniqueName string
param displayName string
param siteUrls string[]
param identifierUris string[] = []

@description('Applications that can access the tasks of the people who sign in to them, without asking for their consent.')
param preAuthorizedClientIds string[] = []

var scopeId = guid(uniqueName, 'access_as_user')

resource app 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: uniqueName
  displayName: displayName
  // Personal accounts, and work or school accounts of any organization.
  signInAudience: 'AzureADandPersonalMicrosoftAccount'
  identifierUris: identifierUris
  spa: { redirectUris: flatten(map(siteUrls, url => ['${url}/auth.html', '${url}/'])) }
  api: {
    requestedAccessTokenVersion: 2
    oauth2PermissionScopes: [
      {
        id: scopeId
        value: 'access_as_user'
        type: 'User'
        isEnabled: true
        adminConsentDisplayName: 'Access your tasks'
        adminConsentDescription: 'Lets the app read and change the tasks of the signed-in user.'
        userConsentDisplayName: 'Access your tasks'
        userConsentDescription: 'Lets the app read and change your tasks.'
      }
    ]
    preAuthorizedApplications: map(preAuthorizedClientIds, clientId => {
      appId: clientId
      delegatedPermissionIds: [scopeId]
    })
  }
}

resource principal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: app.appId
}

output clientId string = app.appId
