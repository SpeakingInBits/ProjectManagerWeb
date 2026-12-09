// The web app on the shared plan. Settings that aren't secret are set here; the
// secrets are Key Vault references the platform resolves with the app's managed identity.
param location string
param appName string
param planId string
param alwaysOn bool
param linuxRuntime string
param sqlServerFqdn string
param sqlDatabaseName string
param keyVaultName string
param githubClientId string
param allowedGitHubUserIds array
param timeZone string
param deployPrincipalId string

var websiteContributor = 'de139f84-1756-47ae-9be6-808fbbe84772'

var allowedUserSettings = [for (id, i) in allowedGitHubUserIds: {
  name: 'GitHub__AllowedUserIds__${i}'
  value: string(id)
}]

resource site 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: planId
    httpsOnly: true
    clientAffinityEnabled: true // Blazor Server circuits stay on one instance
    siteConfig: {
      linuxFxVersion: linuxRuntime
      alwaysOn: alwaysOn
      webSocketsEnabled: true // Blazor Server's live connection
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: concat([
        {
          // App Service terminates HTTPS in front of the app; trust its X-Forwarded-* headers
          // so sign-in builds https:// callback URLs.
          name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED'
          value: 'true'
        }
        {
          // Passwordless: the app signs in to SQL with its managed identity. The longer
          // timeout covers a cold start (getting the first identity token) and a paused
          // serverless database resuming, which can each take most of a minute.
          name: 'ConnectionStrings__Default'
          value: 'Server=tcp:${sqlServerFqdn},1433;Database=${sqlDatabaseName};Authentication=Active Directory Managed Identity;Encrypt=True;Connect Timeout=60;'
        }
        {
          name: 'GitHub__ClientId'
          value: githubClientId
        }
        {
          name: 'GitHub__ClientSecret'
          value: '@Microsoft.KeyVault(VaultName=${keyVaultName};SecretName=GitHub-ClientSecret)'
        }
        {
          name: 'GitHub__PrivateKey'
          value: '@Microsoft.KeyVault(VaultName=${keyVaultName};SecretName=GitHub-PrivateKey)'
        }
        {
          // Optional: until this secret exists in Key Vault, webhooks are simply off.
          name: 'GitHub__WebhookSecret'
          value: '@Microsoft.KeyVault(VaultName=${keyVaultName};SecretName=GitHub-WebhookSecret)'
        }
        {
          name: 'App__TimeZone'
          value: timeZone
        }
      ], allowedUserSettings)
    }
  }
}

// GitHub Actions' deploy identity may deploy to this app only.
resource deployAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: site
  name: guid(site.id, deployPrincipalId, websiteContributor)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', websiteContributor)
    principalId: deployPrincipalId
    principalType: 'ServicePrincipal'
  }
}

output principalId string = site.identity.principalId
output defaultHostName string = site.properties.defaultHostName
