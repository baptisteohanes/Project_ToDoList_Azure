extension microsoftGraphV1

param uniqueName string
param displayName string

// Separate from the registration of the site, because Entra does not let an application request a token for itself
// with the address of the MCP server, and to keep the redirects to the local machine out of it.
resource app 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: uniqueName
  displayName: displayName
  signInAudience: 'AzureADandPersonalMicrosoftAccount'
  // Allows the device code flow, for machines without a browser.
  isFallbackPublicClient: true
  // Entra accepts any port.
  publicClient: { redirectUris: ['http://localhost', 'http://127.0.0.1'] }
  api: { requestedAccessTokenVersion: 2 }
}

resource principal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: app.appId
}

output clientId string = app.appId
