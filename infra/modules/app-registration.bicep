extension microsoftGraphV1

param uniqueName string
param displayName string
param siteUrls string[]
param identifierUris string[] = []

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
        id: guid(uniqueName, 'access_as_user')
        value: 'access_as_user'
        type: 'User'
        isEnabled: true
        adminConsentDisplayName: 'Access your tasks'
        adminConsentDescription: 'Lets the app read and change the tasks of the signed-in user.'
        userConsentDisplayName: 'Access your tasks'
        userConsentDescription: 'Lets the app read and change your tasks.'
      }
    ]
  }
}

resource principal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: app.appId
}

output clientId string = app.appId
