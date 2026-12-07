targetScope = 'subscription'

@description('Deployment region.')
param location string = 'westeurope'

@description('Name of the resource group to create.')
param resourceGroupName string = 'rg-autocast-dev-f6c8'

@description('Name of the App Service plan.')
param appServicePlanName string = 'asp-autocast-dev-f6c8'

@description('Globally unique name of the web app.')
param webAppName string = 'app-autocast-dev-f6c8'

@description('Globally unique name of the PostgreSQL server.')
param postgresServerName string = 'pg-autocast-dev-f6c8'

@description('Globally unique name of the Key Vault.')
param keyVaultName string = 'kv-autocast-dev-f6c8'

param logAnalyticsName string = 'log-autocast-dev-f6c8'
param appInsightsName string = 'appi-autocast-dev-f6c8'

@description('Non-reserved PostgreSQL administrator login.')
param postgresAdminLogin string = 'autocastadmin'

@secure()
@description('Generated once per deployment; keep the value for subsequent deployments.')
param postgresAdminPassword string

@description('Outbound IP addresses of the web app. Populate after the first deployment; do not use 0.0.0.0.')
param allowedWebOutboundIps string[] = []

@description('Versionless Key Vault URI of the restricted application database connection secret. Leave empty only during initial bootstrap.')
param applicationConnectionSecretUri string = ''

param sessionId string = 'f6c8c5af-0be8-49b7-add6-5b45e1dc1cc7'
param deployedBy string = 'Emanuele Bartolesi'
param createdAt string = '2026-09-25T15:42:00Z'

@description('Microsoft Entra object ID of the deployer, granted Key Vault Secrets Officer.')
param deployerObjectId string

var tags = {
  'app-onboard-skill': 'true'
  'app-onboard-session-id': sessionId
  'created-at': createdAt
  environment: 'autocast-dev-f6c8'
  'deployed-by': deployedBy
}

resource resourceGroup 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
  tags: tags
}

module application 'resources.bicep' = {
  name: 'autocast-resources'
  scope: resourceGroup
  params: {
    location: location
    tags: tags
    appServicePlanName: appServicePlanName
    webAppName: webAppName
    postgresServerName: postgresServerName
    keyVaultName: keyVaultName
    logAnalyticsName: logAnalyticsName
    appInsightsName: appInsightsName
    postgresAdminLogin: postgresAdminLogin
    postgresAdminPassword: postgresAdminPassword
    allowedWebOutboundIps: allowedWebOutboundIps
    applicationConnectionSecretUri: applicationConnectionSecretUri
    deployerObjectId: deployerObjectId
  }
}

output webAppHostName string = application.outputs.webAppHostName
output postgresHostName string = application.outputs.postgresHostName
output vaultUri string = application.outputs.vaultUri
output possibleWebOutboundIpAddresses string = application.outputs.possibleWebOutboundIpAddresses
