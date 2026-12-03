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

A GitHub App is used for sign-in now. Later phases also use it to read issues and pull
requests (read-only) and to receive webhooks.

1. Go to **GitHub → Settings → Developer settings → GitHub Apps → New GitHub App**
   (<https://github.com/settings/apps/new>). To own the app as an organization, use
   the organization's **Settings → Developer settings → GitHub Apps** instead.
2. Fill in:
   - **GitHub App name:** anything unique on GitHub, e.g. `yourname-project-manager`.
   - **Homepage URL:** your repo URL is fine.
   - **Callback URL:** `https://localhost:7191/signin-github`.
     Add your Azure URL here later (`https://<your-app>.azurewebsites.net/signin-github`).
     A GitHub App can have up to 10 callback URLs.
   - **Webhook:** untick **Active** for now.
   - **Permissions:** leave the defaults. Sign-in needs no extra permissions.
   - **Where can this GitHub App be installed?** "Only on this account" is fine for
     sign-in. If you later want it to read repos in an organization as well as your
     personal account, choose "Any account".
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

## 4. Run

```powershell
dotnet run --project src/ProjectManagerWeb --launch-profile https
```

Open <https://localhost:7191>. You are sent to GitHub to sign in, then back to the
dashboard. The database (`ProjectManagerWeb` on LocalDB) is created and migrated
automatically on startup.

If a setting is missing, the app stops at startup and names it, for example
`GitHub:ClientId is missing. See docs/setup.md.`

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
