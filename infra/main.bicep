// Everything ProjectManagerWeb needs in Azure. Deploy at subscription scope:
//   az deployment sub create --location westus2 --template-file infra/main.bicep --parameters infra/main.local.bicepparam
// See docs/deploy.md.
//
// Two resource groups:
// - a shared one for the Linux App Service plan and the web apps on it, so more sites can
//   join the plan later (App Service only moves apps between plans in the same group);
// - one for this app's own data: Azure SQL, Key Vault and the GitHub deploy identity.
targetScope = 'subscription'

@description('Azure region for everything.')
param location string = 'westus2'

@description('Resource group for the shared App Service plan and the web apps on it.')
param webResourceGroupName string = 'rg-speakinginbits-web'

@description('Resource group for this app\'s database, Key Vault and deploy identity.')
param appResourceGroupName string = 'rg-projectmanager'

@description('Shared Linux App Service plan.')
param planName string = 'asp-speakinginbits-linux'

@description('Plan size. B1 is always on; F1 is free but sleeps when idle.')
@allowed(['F1', 'B1', 'B2', 'B3', 'S1', 'P0v3', 'P1v3'])
param planSku string = 'B1'

@description('App Service Linux runtime. Since .NET 11 it is "dotnet|<major>"; older versions were "DOTNETCORE|<major>.0". List them with: az webapp list-runtimes --os linux')
param linuxRuntime string = 'dotnet|11'

@description('False to use an existing plan named planName in webResourceGroupName instead of creating it.')
param createPlan bool = true

@description('Keep the app always on. The Free (F1) tier doesn\'t allow it: with createPlan = false on an F1 plan, set this to false.')
param alwaysOn bool = planSku != 'F1'

@description('Web app name; the site is https://<appName>.azurewebsites.net. Must be globally unique.')
@minLength(2)
@maxLength(60)
param appName string

@description('Azure SQL logical server name; globally unique.')
param sqlServerName string = '${appName}-sql'

param sqlDatabaseName string = 'projectmanager'

@description('Key Vault name: 3-24 letters, digits and hyphens, globally unique.')
@maxLength(24)
param keyVaultName string = 'kv-${uniqueString(subscription().id, appName)}'

@description('Your Entra ID object ID (az ad signed-in-user show --query id -o tsv). Becomes the database admin and can manage Key Vault secrets.')
param adminObjectId string

@description('Your sign-in name (az ad signed-in-user show --query userPrincipalName -o tsv), shown as the database admin.')
param adminLogin string

@description('Start of the OIDC subject GitHub sends for the repository allowed to deploy. Read it with: gh api repos/<owner>/<name>/actions/oidc/customization/sub --jq .sub_claim_prefix. Repos with immutable subjects use "repo:<owner>@<id>/<name>@<id>"; others use "repo:<owner>/<name>".')
param githubSubjectPrefix string = 'repo:SpeakingInBits@7307281/ProjectManagerWeb@1481595342'

@description('GitHub App client ID (not secret).')
param githubClientId string

@description('Numeric GitHub user IDs allowed to sign in.')
param allowedGitHubUserIds array

@description('IANA time zone for due dates.')
param timeZone string = 'America/Los_Angeles'

resource webRg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: webResourceGroupName
  location: location
}

resource appRg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: appResourceGroupName
  location: location
}

module plan 'modules/plan.bicep' = if (createPlan) {
  scope: webRg
  name: 'plan'
  params: {
    location: location
    planName: planName
    sku: planSku
  }
}

module data 'modules/data.bicep' = {
  scope: appRg
  name: 'data'
  params: {
    location: location
    sqlServerName: sqlServerName
    sqlDatabaseName: sqlDatabaseName
    keyVaultName: keyVaultName
    adminObjectId: adminObjectId
    adminLogin: adminLogin
    deployIdentityName: 'id-${appName}-deploy'
    githubSubjectPrefix: githubSubjectPrefix
  }
}

module web 'modules/web.bicep' = {
  scope: webRg
  name: 'web'
  dependsOn: [plan]
  params: {
    location: location
    appName: appName
    planId: resourceId(subscription().subscriptionId, webResourceGroupName, 'Microsoft.Web/serverfarms', planName)
    alwaysOn: alwaysOn
    linuxRuntime: linuxRuntime
    sqlServerFqdn: data.outputs.sqlServerFqdn
    sqlDatabaseName: sqlDatabaseName
    keyVaultName: keyVaultName
    githubClientId: githubClientId
    allowedGitHubUserIds: allowedGitHubUserIds
    timeZone: timeZone
    deployPrincipalId: data.outputs.deployPrincipalId
  }
}

module appAccess 'modules/app-access.bicep' = {
  scope: appRg
  name: 'app-access'
  params: {
    keyVaultName: keyVaultName
    webAppPrincipalId: web.outputs.principalId
  }
}

output siteUrl string = 'https://${web.outputs.defaultHostName}'
output signInCallbackUrl string = 'https://${web.outputs.defaultHostName}/signin-github'
output keyVaultName string = keyVaultName
output sqlServerFqdn string = data.outputs.sqlServerFqdn
output sqlDatabaseName string = sqlDatabaseName

// For the GitHub repository variables the deploy workflow reads.
output AZURE_CLIENT_ID string = data.outputs.deployClientId
output AZURE_TENANT_ID string = tenant().tenantId
output AZURE_SUBSCRIPTION_ID string = subscription().subscriptionId
output AZURE_WEBAPP_NAME string = appName
