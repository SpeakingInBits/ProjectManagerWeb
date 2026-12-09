# Setup

This app signs in with GitHub and only lets in the GitHub accounts you list. Nothing
specific to one person is committed, so anyone can run their own copy: create your
own GitHub App, put its settings in user-secrets, and add your own GitHub user ID.

## Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- SQL Server LocalDB. It comes with Visual Studio (the "Data storage and processing"
  workload), or install it on its own from the SQL Server Express installer.
  Check with `sqllocaldb info`.

## 1. Create a GitHub App

The same GitHub App signs you in and, optionally, reads your repos' issues and pull
requests (read-only), and can send webhooks so changes show up right away.

1. Go to **GitHub → Settings → Developer settings → GitHub Apps → New GitHub App**
   (<https://github.com/settings/apps/new>). To own the app as an organization, use
   the organization's **Settings → Developer settings → GitHub Apps** instead.
2. Fill in:
   - **GitHub App name:** anything unique on GitHub, e.g. `yourname-project-manager`.
   - **Homepage URL:** your repo URL is fine.
   - **Callback URL:** `https://localhost:7191/signin-github`.
     Add your Azure URL here later (`https://<your-app>.azurewebsites.net/signin-github`).
     A GitHub App can have up to 10 callback URLs.
   - **Webhook:** untick **Active** for now. Step 6 turns it on once the app is hosted.
   - **Permissions:** sign-in needs none. For GitHub sync, see step 5.
   - **Where can this GitHub App be installed?** "Only on this account" is fine if all
     your repos are under the account that owns the app. To read repos from both your
     personal account and an organization, choose "Any account".
3. Click **Create GitHub App**. On the app's page, note the **Client ID** and click
   **Generate a new client secret**. Copy the secret now: GitHub shows it only once.

## 2. Find your GitHub user ID

The allow-list uses your **numeric** user ID, not your username, because usernames can
be renamed and then claimed by someone else.

```powershell
gh api user --jq .id
```

Or open `https://api.github.com/users/<your-username>` and read the `id` field.

## 3. Store your settings in user-secrets

From the repo root:

```powershell
dotnet user-secrets --project src/ProjectManagerWeb set "GitHub:ClientId" "<client id>"
dotnet user-secrets --project src/ProjectManagerWeb set "GitHub:ClientSecret" "<client secret>"
dotnet user-secrets --project src/ProjectManagerWeb set "GitHub:AllowedUserIds:0" "<your numeric user id>"
dotnet user-secrets --project src/ProjectManagerWeb set "App:TimeZone" "America/Los_Angeles"
```

To allow a second account, add `GitHub:AllowedUserIds:1`, and so on.

User-secrets are stored in your user profile, outside the repo, so they are never committed.

## 4. Run (sign-in only)

```powershell
dotnet run --project src/ProjectManagerWeb --launch-profile https
```

Open <https://localhost:7191>. You are sent to GitHub to sign in, then back to the
dashboard. The database (`ProjectManagerWeb` on LocalDB) is created and migrated
automatically on startup.

If a setting is missing, the app stops at startup and names it, for example
`GitHub:ClientId is missing. See docs/setup.md.`

## 5. Turn on GitHub sync (optional)

Sync shows open issues and pull requests for linked projects, including PRs waiting on
your review. Without it, everything else works and pages say sync isn't set up.

1. **Permissions.** On the GitHub App's settings page, open **Permissions & events →
   Repository permissions** and set these to **Read-only**:
   - **Issues** and **Pull requests**: open issues and pull requests.
   - **Checks** and **Commit statuses**: CI status of the default branch.
   - **Contents**: whether the repo has workflow files, and the code scan (project files,
     `global.json`, Dependabot config).
   - **Dependabot alerts**, **Secret scanning alerts** and **Code scanning alerts**:
     open security alert counts.

   Branch rules (rulesets) need only **Metadata**, which every app has. Anything the
   app can't read shows as "unknown" with a note on the project page.

   Leave **Administration** at No access. The app never needs write access.
2. **Private key.** Under **Private keys**, click **Generate a private key**. GitHub
   downloads a `.pem` file. It isn't the client secret: that's a separate short string.
3. **Install the app** on each account whose repos you want to track: from the app's
   settings page, **Install App**, then pick the account and choose all repos or
   selected ones. If you add permissions after installing, GitHub asks each account to
   approve them; accept on the account's **Settings → GitHub Apps** page.
4. **Store the key.** Either put its contents in user-secrets:

   ```powershell
   dotnet user-secrets --project src/ProjectManagerWeb set "GitHub:PrivateKey" (Get-Content "C:\path\to\your-app.private-key.pem" -Raw)
   ```

   or keep the file somewhere outside the repo and point to it:

   ```powershell
   dotnet user-secrets --project src/ProjectManagerWeb set "GitHub:PrivateKeyPath" "C:\path\to\your-app.private-key.pem"
   ```

   Use one or the other. Never commit the `.pem` file. If you stored its contents, you
   can delete the file, or keep it in a password manager to use on another machine.
5. **Restart the app.** Open **Projects → Import from GitHub** to create projects from
   your repos, or link existing projects by editing them. Data is fetched when a page
   shows it and is more than 15 minutes old; **Refresh from GitHub** fetches it now.

## 6. Turn on webhooks (optional)

With webhooks, GitHub tells the app when a linked repo changes (a push, an issue or pull
request, a CI result, a security alert), and the app refreshes that repo within seconds
instead of waiting until a page finds its data stale. Refreshing on page load stays on
as a backup, so a missed delivery only means the old delay.

GitHub has to reach the app, so this is for a hosted copy (see [deploy.md](deploy.md));
a copy on localhost can't receive deliveries.

1. **Make a secret,** a long random string GitHub signs each delivery with:

   ```powershell
   [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
   ```

2. **Give it to the app** as `GitHub:WebhookSecret`. In Azure, it goes in Key Vault (see
   deploy.md). Elsewhere, use an environment variable or user-secrets.
3. **Turn the webhook on.** On the GitHub App's settings page, under **Webhook**:
   - tick **Active**;
   - **Webhook URL:** `https://<your-site>/github/webhook`;
   - **Webhook secret:** the same string.

   Save, then open **Permissions & events** and, under **Subscribe to events**, tick:
   **Check run**, **Check suite**, **Code scanning alert**, **Dependabot alert**,
   **Issues**, **Pull request**, **Pull request review**, **Push**, **Repository**,
   **Secret scanning alert** and **Status**. An event only appears once the app has the
   matching read permission from step 5.
4. **Check it.** On the app's **Advanced** tab, **Recent Deliveries** lists each delivery
   with the app's reply: `202` means a refresh was queued, `204` that the event was
   ignored, `401` that the secret doesn't match, and `404` that the app has no secret.
   **Redeliver** resends one.

Deliveries are refused unless they're signed with the secret. Several deliveries for the
same push arrive together, so the app waits `GitHub:WebhookDelaySeconds` (5 by default)
and refreshes each repo once.

## 7. Install it on your phone (optional)

The app can be added to a phone's home screen, where it opens full screen like an app.
Browsers only offer this over HTTPS (or on `localhost`), so use the hosted copy.

- **Android (Chrome):** open the site, sign in, then choose **Install app** (or
  **Add to Home screen**) from the ⋮ menu.
- **iPhone/iPad (Safari):** open the site, sign in, then tap **Share** → **Add to Home Screen**.

It still needs the server: with no network it shows a "You're offline" page and reloads
when the connection returns. Nothing is stored for offline use. The files involved are
`wwwroot/manifest.webmanifest`, `wwwroot/service-worker.js`, `wwwroot/offline.html` and
the icons in `wwwroot/icons/`; bump `CACHE` in the service worker when the offline page
changes.

## Tests

```powershell
dotnet test
```

The integration tests start the real app against a temporary LocalDB database, which
they delete when they finish. To use another SQL Server instead, set the
`TEST_SQL_CONNECTION` environment variable to a connection string without a database
name. CI does this with a SQL Server container (`.github/workflows/ci.yml`).

## Settings reference

| Setting | Secret? | Purpose |
|---|---|---|
| `ConnectionStrings:Default` | In Azure, yes | Database. Defaults to LocalDB in Development. |
| `GitHub:ClientId` | No | Your GitHub App's client ID. |
| `GitHub:ClientSecret` | **Yes** | Your GitHub App's client secret. |
| `GitHub:AllowedUserIds` | No | Numeric GitHub user IDs allowed to sign in. |
| `GitHub:PrivateKey` | **Yes** | The GitHub App's private key (PEM). Turns on GitHub sync. |
| `GitHub:PrivateKeyPath` | No | Instead of `PrivateKey`: path to the `.pem` file. |
| `GitHub:WebhookSecret` | **Yes** | The GitHub App's webhook secret. Turns on webhooks (needs sync). |
| `GitHub:WebhookDelaySeconds` | No | Wait this long after a delivery so a burst is fetched once. Default `5`. |
| `GitHub:RefreshAfterMinutes` | No | Refetch GitHub data older than this. Default `15`. |
| `GitHub:StalePullRequestDays` | No | Flag pull requests open longer than this. Default `14`. |
| `GitHub:StaleProjectDays` | No | Flag active projects with no pushes for this many days. Default `180`. |
| `App:TimeZone` | No | Time zone for "today" and due dates, e.g. `America/Los_Angeles`. Empty means the server's zone (UTC on Azure). |
| `Database:MigrateOnStartup` | No | Apply EF Core migrations at startup. Default `true`. |

In Azure App Service settings (or any environment variables), replace `:` with `__`,
for example `GitHub__AllowedUserIds__0`.

## Database migrations

After changing the model in `src/ProjectManagerWeb/Data`:

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project src/ProjectManagerWeb --output-dir Data/Migrations -- --environment Development
```
