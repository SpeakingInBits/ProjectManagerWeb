# Deploying to Azure

The app runs on Azure App Service (Linux), with its data in Azure SQL. It uses no
passwords or stored Azure credentials:

- **Database:** the app signs in to Azure SQL with its **managed identity**, and you sign in with Entra ID. SQL passwords are turned off. The SQL firewall allows all Azure services, so any Azure resource, in any tenant, can reach the server; only Entra ID sign-in keeps them out. To narrow it, replace the `AllowAllWindowsAzureIps` rule with the web app's outbound IP addresses (`az webapp show --query possibleOutboundIpAddresses`).
- **Secrets:** the GitHub App's client secret and private key live in **Key Vault**. App Service reads them for the app through Key Vault references.
- **Deploys:** GitHub Actions signs in to Azure with **OIDC** as a dedicated deploy identity that can only deploy this one app.

Everything is defined in [`infra/main.bicep`](../infra/main.bicep). It creates two resource groups:

| Resource group | Contents |
|---|---|
| `rg-speakinginbits-web` | A shared **Linux App Service plan** (B1 by default) and the web app. More sites can be added to this plan later; App Service only moves apps between plans in the same resource group and region. |
| `rg-projectmanager` | Azure SQL server and database (free offer), Key Vault, and the GitHub deploy identity. |

**Cost:**
- **App Service:** B1 Linux is about $13/month (Free F1 is $0 but sleeps when idle).
- **Azure SQL:** the free offer is $0. It pauses, rather than bills, if the monthly free allowance runs out.
- **Key Vault:** a few cents.

## Prerequisites

```powershell
winget install --exact --id Microsoft.AzureCLI
```

Open a new terminal, then:

```powershell
az login
az bicep install
```

Check that App Service offers the .NET 11 runtime on Linux (it's listed as `dotnet:11`; the template's `linuxRuntime` parameter is `dotnet|11`):

```powershell
az webapp list-runtimes --os linux --query "[?contains(@, 'dotnet') || contains(@, 'DOTNET')]"
```

## 1. Fill in the parameters

```powershell
Copy-Item infra/main.example.bicepparam infra/main.local.bicepparam
az ad signed-in-user show --query "{objectId: id, login: userPrincipalName}"
```

Edit `infra/main.local.bicepparam` (it's git-ignored):
- `appName`: lowercase letters, digits and hyphens. It becomes `https://<appName>.azurewebsites.net` and must be unique across Azure.
- `adminObjectId` and `adminLogin`: from the command above.
- `githubClientId`, and your numeric GitHub user ID(s) in `allowedGitHubUserIds`.
- In a fork, `githubSubjectPrefix`: how GitHub names your repository when it signs in to Azure. Read it with the command below, using your fork's owner and name. Repositories with GitHub's immutable subjects include numeric IDs (`repo:owner@123/name@456`); if it doesn't match, the deploy fails to sign in with `AADSTS700213: No matching federated identity record found`.

```powershell
gh api repos/<owner>/<name>/actions/oidc/customization/sub --jq .sub_claim_prefix
```

## 2. Create the resources

Preview what will be created:

```powershell
az deployment sub what-if --location westus2 --template-file infra/main.bicep --parameters infra/main.local.bicepparam
```

Then create it and print the outputs (you need them below):

```powershell
az deployment sub create --name projectmanager --location westus2 --template-file infra/main.bicep --parameters infra/main.local.bicepparam --query properties.outputs
```

Re-running the same command later is safe; it updates to match the template. That includes the web app's settings: each run replaces them with the template's, so a setting you add in the portal is removed. Add settings you want to keep to `infra/modules/web.bicep` instead.

## 3. Put the secrets in Key Vault

Use the `keyVaultName` output. The client secret is the GitHub App's (the same value as `GitHub:ClientSecret` in your user-secrets). If you no longer have it, generate a new one on the app's page.

```powershell
$kv = "<keyVaultName output>"
az keyvault secret set --vault-name $kv --name GitHub-ClientSecret --value "<client secret>"
```

For the private key, store the `.pem` on one line with `\n` escapes (the app accepts that form). Writing it to a temp file avoids shell quoting problems:

```powershell
$pem = (Get-Content "C:\path\to\your-app.private-key.pem" -Raw).Trim().Replace("`r", "").Replace("`n", "\n")
Set-Content -Path "$env:TEMP\github-key.txt" -Value $pem -NoNewline -Encoding ascii
az keyvault secret set --vault-name $kv --name GitHub-PrivateKey --file "$env:TEMP\github-key.txt" --encoding ascii
Remove-Item "$env:TEMP\github-key.txt"
```

If you deleted the `.pem`, generate a new private key on the GitHub App's page and use that file.

## 4. Let the app into its database

The app's managed identity needs a database user. In the Azure portal:
1. Open the **SQL database** and choose **Query editor**.
2. Sign in with Entra ID. If it offers to add your IP to the firewall, accept.
3. Run this, with your `appName`:

```sql
CREATE USER [<appName>] FROM EXTERNAL PROVIDER;
ALTER ROLE db_owner ADD MEMBER [<appName>];
```

The app needs `db_owner` because it applies its own database migrations on startup.

## 5. Add the site's sign-in callback to the GitHub App

On the GitHub App's settings page, add the `signInCallbackUrl` output (`https://<appName>.azurewebsites.net/signin-github`) as a **Callback URL**. Keep the localhost one for local development.

## 6. Connect GitHub Actions

Set the repository variables the deploy workflow reads, using the deployment outputs. They identify Azure resources but aren't secrets:

```powershell
gh variable set AZURE_CLIENT_ID --repo SpeakingInBits/ProjectManagerWeb --body "<AZURE_CLIENT_ID output>"
gh variable set AZURE_TENANT_ID --repo SpeakingInBits/ProjectManagerWeb --body "<AZURE_TENANT_ID output>"
gh variable set AZURE_SUBSCRIPTION_ID --repo SpeakingInBits/ProjectManagerWeb --body "<AZURE_SUBSCRIPTION_ID output>"
gh variable set AZURE_WEBAPP_NAME --repo SpeakingInBits/ProjectManagerWeb --body "<appName>"
```

The workflow runs in a GitHub environment named `production`, which GitHub creates on the first run. You can add protection rules to it, such as required approval, under **Settings → Environments**.

## 7. Deploy

Every push to `main` deploys once CI passes on it. To deploy now:

```powershell
gh workflow run deploy.yml --repo SpeakingInBits/ProjectManagerWeb
```

The app was created before its secrets existed, and App Service caches what it found then. A restart doesn't re-read Key Vault references; a configuration change does. So re-run the deployment command from step 2 once, after step 3. It changes nothing else:

```powershell
az deployment sub create --name projectmanager --location westus2 --template-file infra/main.bicep --parameters infra/main.local.bicepparam --query properties.outputs
```

Open `https://<appName>.azurewebsites.net`. You should be sent to GitHub to sign in, then land on the dashboard. The first load after the database has been idle can take up to a minute while Azure SQL resumes.

## 8. Turn on webhooks (optional)

Webhooks let GitHub tell the site when a linked repo changes, so it refreshes within seconds. The template already points `GitHub:WebhookSecret` at a Key Vault secret named `GitHub-WebhookSecret`; until that secret exists, webhooks are off and everything else works.

1. Make a secret and store it, using the `keyVaultName` output:

   ```powershell
   $kv = "<keyVaultName output>"
   $secret = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
   az keyvault secret set --vault-name $kv --name GitHub-WebhookSecret --value $secret --output none
   $secret
   ```

   Copy the printed value for the next step. You can also do this in [Azure Cloud Shell](https://shell.azure.com).
2. Re-run the deployment command from step 2, so App Service reads the new secret.
3. On the GitHub App's settings page, turn on the webhook with URL `https://<appName>.azurewebsites.net/github/webhook` and that secret, and subscribe to the events listed in [setup.md, step 6](setup.md#6-turn-on-webhooks-optional).
4. On the app's **Advanced** tab, **Recent Deliveries** should show `200` for GitHub's first `ping`, then `202` for repo changes.

## Troubleshooting

- **Webhook deliveries get `404`:** the site has no webhook secret. Check `GitHub-WebhookSecret` exists in Key Vault and its reference has a green check under the web app's **Environment variables**, then re-run the deployment command. **`401`:** the secret in Key Vault and the one on the GitHub App differ.

- **Logs:** `az webapp log tail --resource-group rg-speakinginbits-web --name <appName>`.
- **Key Vault references:** in the portal, open the web app's **Environment variables**. Each Key Vault reference should show a green check. A green check means App Service can read the secret *now*; the app may still hold a value cached before the secret existed. Re-run the deployment command to refresh it.
- **"The GitHub App private key isn't a valid PEM private key"** at startup: usually that stale cached value. Re-run the deployment command. If it persists, check the secret was stored as described in step 3.
- **The site doesn't start within 10 minutes after a deploy:** read the startup log with `az webapp log startup show --resource-group rg-speakinginbits-web --name <appName>`.
- **Deploying a zip by hand from Windows:** Windows PowerShell's `Compress-Archive` writes backslashes into zip paths, and Linux App Service rejects that zip (Kudu returns 400). The deploy workflow doesn't have this problem.
- **"Login failed for user '<token-identified principal>'":** step 4 hasn't been done, or used a different name than the app.

## Adding another site to the shared plan

Create the new web app on the same plan, in `rg-speakinginbits-web`. With this repo's Bicep, use `createPlan = false`. With the CLI:

```powershell
az webapp create --resource-group rg-speakinginbits-web --plan asp-speakinginbits-linux --name <new-app> --runtime "dotnet:11"
```

## Removing it

```powershell
az group delete --name rg-projectmanager
az webapp delete --resource-group rg-speakinginbits-web --name <appName>
```

Delete `rg-speakinginbits-web` too only if no other sites use the plan. Key Vault keeps a deleted vault for 90 days (soft delete), so its name stays taken until then, and deploying again with the same `appName` fails on the Key Vault. To deploy again sooner, purge it first, or set `keyVaultName` in your parameters file to a different name:

```powershell
az keyvault purge --name <keyVaultName output>
```
