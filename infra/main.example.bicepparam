// Copy to infra/main.local.bicepparam (git-ignored) and fill in your own values.
using 'main.bicep'

param appName = 'yourname-projects'
param adminObjectId = '00000000-0000-0000-0000-000000000000' // az ad signed-in-user show --query id -o tsv
param adminLogin = 'you@example.com' // az ad signed-in-user show --query userPrincipalName -o tsv
param githubClientId = 'Iv23...'
param allowedGitHubUserIds = [
  1234567
]

// Optional overrides (defaults shown):
// param location = 'westus2'
// param planSku = 'B1'
// param createPlan = true
// param alwaysOn = true // false when using an existing F1 plan
// param timeZone = 'America/Los_Angeles'
// param githubSubjectPrefix = 'repo:SpeakingInBits@7307281/ProjectManagerWeb@1481595342' // set this in a fork; see docs/deploy.md
