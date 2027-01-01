targetScope = 'resourceGroup'

@description('Region of every resource except the static site, whose content is distributed globally anyway.')
param location string = resourceGroup().location

@description('Static Web Apps is only offered in a few regions.')
@allowed(['centralus', 'eastasia', 'eastus2', 'westeurope', 'westus2'])
param staticSiteLocation string = 'westeurope'

@description('Client id of the app registration created by identity.bicep. Until it is set, the API refuses every request.')
param entraClientId string = ''

@description('Custom domain of the site, such as "todo.example.com". Its CNAME record must already point to the default address of the site. Empty for none.')
param customDomain string = ''

@description('Uses the free tier of Cosmos DB: one account per subscription, and not on internal Microsoft subscriptions. Otherwise the account is serverless. Cannot be changed later.')
param cosmosFreeTier bool = false

@description('.NET version of the Functions runtime. Must match TargetFramework in api/TodoApi.csproj.')
param dotnetVersion string = '10.0'

var suffix = uniqueString(resourceGroup().id)
var deploymentContainer = 'deployments'
var databaseName = 'todo'
var customDomains = empty(customDomain) ? [] : [toLower(customDomain)]

// Cosmos DB includes 1000 RU/s in its free tier, here shared by both containers.
var freeThroughput = 1000

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-todo-${suffix}'
  location: location
}

// Storage: attachments, plus what the Functions host needs. Accessible with the managed identity only, no keys.
resource storage 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'sttodo${suffix}'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    // Explicit, so that a deployment restores it on an account where a policy turned it off.
    publicNetworkAccess: 'Enabled'
    networkAcls: { defaultAction: 'Allow', bypass: 'AzureServices' }
  }

  resource blobs 'blobServices' = {
    name: 'default'

    resource attachments 'containers' = { name: 'attachments' }
    resource deployments 'containers' = { name: deploymentContainer }
  }
}

var storageBlobDataOwner = 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b'

resource storageAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storage
  name: guid(storage.id, identity.id, storageBlobDataOwner)
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataOwner)
  }
}

resource cosmos 'Microsoft.DocumentDB/databaseAccounts@2024-11-15' = {
  name: 'cosmos-todo-${suffix}'
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    enableFreeTier: cosmosFreeTier
    capabilities: cosmosFreeTier ? [] : [{ name: 'EnableServerless' }]
    capacity: cosmosFreeTier ? { totalThroughputLimit: freeThroughput } : null
    consistencyPolicy: { defaultConsistencyLevel: 'Session' }
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
    minimalTlsVersion: 'Tls12'
    locations: [{ locationName: location, failoverPriority: 0 }]
  }

  resource database 'sqlDatabases' = {
    name: databaseName
    properties: {
      resource: { id: databaseName }
      options: cosmosFreeTier ? { throughput: freeThroughput } : {}
    }

    // Private documents of each user: profile, categories and My Day.
    resource users 'containers' = {
      name: 'users'
      properties: {
        resource: {
          id: 'users'
          partitionKey: { kind: 'Hash', paths: ['/pk'] }
          defaultTtl: -1
        }
      }
    }

    // Lists together with their tasks.
    resource lists 'containers' = {
      name: 'lists'
      properties: {
        resource: {
          id: 'lists'
          partitionKey: { kind: 'Hash', paths: ['/pk'] }
          indexingPolicy: {
            indexingMode: 'consistent'
            includedPaths: [
              { path: '/pk/?' }
              { path: '/type/?' }
              { path: '/order/?' }
              { path: '/completed/?' }
              { path: '/title/?' }
              { path: '/note/?' }
              { path: '/move/targetId/?' }
            ]
            excludedPaths: [{ path: '/*' }]
            compositeIndexes: [
              [
                { path: '/order', order: 'descending' }
                { path: '/id', order: 'ascending' }
              ]
            ]
          }
        }
      }
    }
  }

  resource dataAccess 'sqlRoleAssignments' = {
    name: guid(identity.id, 'data-contributor')
    properties: {
      principalId: identity.properties.principalId
      // Built-in "Cosmos DB Data Contributor".
      roleDefinitionId: '${cosmos.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002'
      scope: cosmos.id
    }
  }
}

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-todo-${suffix}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    // Stays within the 5 GB per month that are free.
    workspaceCapping: { dailyQuotaGb: json('0.15') }
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-todo-${suffix}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
  }
}

resource site 'Microsoft.Web/staticSites@2024-04-01' = {
  name: 'stapp-todo-${suffix}'
  location: staticSiteLocation
  // Linking the API requires the Standard plan.
  sku: { name: 'Standard', tier: 'Standard' }
  properties: { stagingEnvironmentPolicy: 'Disabled' }

  // Validated with the CNAME record, so the domain can be hosted by any DNS provider.
  resource domains 'customDomains' = [for domain in customDomains: {
    name: domain
    properties: { validationMethod: 'cname-delegation' }
  }]

  // Serves the API at /api on the addresses of the site.
  resource backend 'linkedBackends' = {
    name: 'api'
    properties: {
      backendResourceId: api.id
      region: location
    }
  }
}

// Flex Consumption: the consumption plan that runs current .NET versions on Linux, with a monthly free grant.
resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'plan-todo-${suffix}'
  location: location
  kind: 'functionapp'
  sku: { name: 'FC1', tier: 'FlexConsumption' }
  properties: { reserved: true }
}

resource api 'Microsoft.Web/sites@2024-04-01' = {
  name: 'func-todo-${suffix}'
  location: location
  kind: 'functionapp,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    publicNetworkAccess: 'Enabled'
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${storage.properties.primaryEndpoints.blob}${deploymentContainer}'
          authentication: {
            type: 'UserAssignedIdentity'
            userAssignedIdentityResourceId: identity.id
          }
        }
      }
      runtime: { name: 'dotnet-isolated', version: dotnetVersion }
      scaleAndConcurrency: { instanceMemoryMB: 512, maximumInstanceCount: 40 }
    }
    siteConfig: {
      minTlsVersion: '1.2'
      // The site and the API share an address. Explicit, so that a deployment removes the origins allowed earlier.
      cors: { allowedOrigins: [] }
      appSettings: [
        { name: 'AzureWebJobsStorage__accountName', value: storage.name }
        { name: 'AzureWebJobsStorage__credential', value: 'managedidentity' }
        { name: 'AzureWebJobsStorage__clientId', value: identity.properties.clientId }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
        { name: 'AZURE_CLIENT_ID', value: identity.properties.clientId }
        { name: 'COSMOS_ENDPOINT', value: cosmos.properties.documentEndpoint }
        { name: 'COSMOS_DATABASE', value: databaseName }
        { name: 'STORAGE_BLOB_ENDPOINT', value: storage.properties.primaryEndpoints.blob }
        { name: 'ENTRA_CLIENT_ID', value: entraClientId }
      ]
    }
  }
  dependsOn: [storageAccess]

  resource ftp 'basicPublishingCredentialsPolicies' = {
    name: 'ftp'
    properties: { allow: false }
  }

  resource scm 'basicPublishingCredentialsPolicies' = {
    name: 'scm'
    properties: { allow: false }
  }

  // Linking makes Azure refuse every request that does not come through the site. This keeps that rule, except for
  // the MCP server, which the site cannot serve. It does not identify users: the API still checks their tokens.
  resource auth 'config' = {
    name: 'authsettingsV2'
    properties: {
      platform: { enabled: true }
      globalValidation: {
        requireAuthentication: true
        unauthenticatedClientAction: 'Return401'
        // Same routes as in api/Mcp/McpEndpoint.cs.
        excludedPaths: ['/mcp', '/.well-known/oauth-protected-resource/mcp']
      }
      identityProviders: {
        azureStaticWebApps: {
          enabled: true
          registration: { clientId: site.properties.defaultHostname }
        }
      }
    }
    // Linking writes these settings too, so they have to come after it.
    dependsOn: [site::backend]
  }
}

output siteName string = site.name
output siteUrl string = 'https://${site.properties.defaultHostname}'
output apiName string = api.name
@description('Address of the API on the Function App itself, which only accepts requests from the site.')
output apiDirectUrl string = 'https://${api.properties.defaultHostName}/api'
output mcpUrl string = 'https://${api.properties.defaultHostName}/mcp'
