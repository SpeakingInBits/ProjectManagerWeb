# ProjectManagerWeb

A personal project tracker built with Blazor on .NET 11. It keeps software projects and
everyday ones (car, home, ...) in one place, each with tasks and due dates. Projects
linked to GitHub also show their open issues and pull requests, repo health, and whether
their .NET versions are still supported.

Sign-in is with GitHub and limited to the accounts you list, so you can host it publicly
for yourself. Nothing account-specific is committed, so anyone can run their own copy.

![Dashboard with sample data](docs/images/dashboard.png)

More screenshots, with sample data: [docs/screenshots.md](docs/screenshots.md).

## Features

### Projects and tasks
- **Areas** group projects (Software, Car and Home to start); add, rename, reorder and delete them.
- **Projects** have a status (active, on hold, completed, archived), a description, and an optional link to a GitHub repo.
- **Tasks** have due dates, priority and notes, and can be marked done from any list. The Tasks page lists every open task, soonest first.
- **Repeating tasks** for things that come due again (renewals, certificates, car registration, oil changes): every N days, weeks, months or years.
  - **Fixed schedule:** counted from the due date. Done late, the next date skips any that have already passed.
  - **Movable:** counted from the day it's done, e.g. an oil change 3 months after the last one.
  - Completing one keeps it as history and adds the next; marking it not done again takes the next one back. Monthly dates on the 31st fall on the last day of shorter months, then return to the 31st.
- **Prep steps** for tasks that need getting ready for, like ordering a filter 20 days before changing it:
  - each is due a set number of days before its task and moves with it;
  - listed under the task on its project, and on their own on the Tasks page and dashboard when due;
  - completing the task closes its open prep steps, and a repeating task comes back with fresh ones.

### Dashboard
- Overdue and due-this-week tasks across every project, and active projects by area.
- For linked repos:
  - **GitHub:** PRs waiting on your review, PRs open longer than 14 days, Dependabot PRs, open issues, and repos that couldn't be refreshed.
  - **Repo health:** open security alerts, failing CI, default branches without a PR rule, repos without CI, and a "needs a look" list.
  - **Maintenance:** projects on out-of-support or soon-unsupported .NET, secrets kept only in user-secrets, missing Dependabot config, and stale projects.

### GitHub sync
- Reads repos through a **read-only GitHub App**. It never needs write access.
- **Import from GitHub** creates projects from the repos the app is installed on, across your personal account and organizations.
- **Data:** open issues and pull requests are cached in the database. Pages show the cached copy instantly and refresh it in the background when it's more than 15 minutes old, and **Refresh from GitHub** fetches it now.
- **Webhooks (optional):** on a hosted copy, GitHub tells the app when a linked repo changes (pushes, issues, pull requests, CI results, security alerts) and it refreshes that repo within seconds. Deliveries must be signed with the shared secret, and a burst for one push is fetched once. Refresh-on-view stays as the backstop.
- **Order and errors:** saves are newer-only, so a slow, older fetch can never overwrite newer data. If GitHub can't be reached, the last good data stays, with the error shown next to it.

### Repo health
- **Branch protection:** which ruleset rules apply to the default branch (PR required, status checks, force pushes blocked, ...).
- **Security alerts:** open Dependabot (with the critical/high count), secret-scanning and code-scanning alerts.
- **CI:** whether checks pass on the default branch's latest commit, and whether the repo has any workflows.
- **Unknowns are labelled:** a feature that's off or a permission that's missing shows as **unknown with a note**, never as "all clear".

### Code scanning and .NET support
- When a repo's default branch gets a new commit, its project files, `Directory.Build.props` and `global.json` are read to find:
  - **target frameworks**, labelled supported, ending within 6 months, or out of support using Microsoft's own release dates (for example, .NET 8 and 9 ended Nov 10, 2026; .NET 10 and 11 run to Nov 14, 2028);
  - the **SDK** pinned in `global.json`;
  - **where secrets live**: user-secrets or Azure Key Vault, with a manual override on the project form. Values are never stored;
  - whether **Dependabot** is configured.
- **Stale projects:** active projects with no pushes in 180 days, or archived on GitHub.

### Campaigns
- One piece of work across many projects, like ".NET 11 upgrade": a task in each chosen project, a shared due date, and a progress view.
- Pick projects by hand or with one click from the scan: below the target, on out-of-support .NET, support ending soon, or secrets only in user-secrets. The dashboard's Maintenance section links straight to a pre-filled campaign.
- **Upgrade campaigns complete themselves:** a project's task is marked done, with the commit noted, as soon as a code scan shows every .NET target at the target version or later. Projects already there can't be added.
- Active campaigns show on the dashboard, and campaign tasks carry a badge linking back to the campaign.

### Hosting on Azure
- Runs on Azure App Service (Linux) with Azure SQL (free offer) and Key Vault, all defined in Bicep (`infra/`).
- No passwords or stored credentials:
  - the app reaches SQL with its managed identity;
  - its GitHub App secrets are Key Vault references;
  - GitHub Actions deploys `main` by signing in to Azure with OIDC.
- The App Service plan sits in a shared resource group, so more sites can be added to it later.

### On your phone
- **Installable app (PWA):** add it to your home screen from Chrome on Android or Safari on iOS and it opens full screen, with its own icon, and lays out around the notch. With no network it shows an offline page instead of a browser error. See [docs/setup.md](docs/setup.md#7-install-it-on-your-phone-optional).

### Sign-in and access
- GitHub sign-in only, limited to an allow-list of numeric GitHub user IDs (IDs can't be renamed and reused like usernames).
- The allow-list is checked at sign-in and on every request, including Blazor's live connection.
- Missing or invalid settings stop the app at startup with a message naming the setting.

## Getting started

See [docs/setup.md](docs/setup.md). In short:
1. Create a GitHub App.
2. Put its client ID and secret and your numeric GitHub user ID into user-secrets, then `dotnet run`.
3. To turn on GitHub sync, add the app's private key, give it the read-only permissions listed in the setup guide, and install it on your accounts.

To host it on Azure (App Service, Azure SQL and Key Vault, deployed by GitHub Actions), see [docs/deploy.md](docs/deploy.md).

## Development

- `dotnet test` runs unit tests, integration tests and browser (E2E) tests. The integration tests start the real app against a temporary LocalDB database and a fake GitHub API.
- The E2E tests (`tests/ProjectManagerWeb.E2ETests`) drive the same app in headless Chromium through Playwright. Install the browser once, after a build:

  ```powershell
  dotnet build
  pwsh tests/ProjectManagerWeb.E2ETests/bin/Debug/net11.0/playwright.ps1 install chromium
  ```

  Run only the fast tests with `dotnet test tests/ProjectManagerWeb.Tests` (or `--filter "Category!=E2E"`), and only the browser tests with `dotnet test tests/ProjectManagerWeb.E2ETests`. Set `HEADED=1` to watch them in a browser window.
- CI (GitHub Actions) runs the same tests on Ubuntu against a SQL Server container, the browser tests last.
- Database changes use EF Core migrations, which are applied on startup. [docs/setup.md](docs/setup.md) has the commands.

## Tech

- **App:** ASP.NET Core Blazor (interactive server) on .NET 11.
- **Data:** EF Core with SQL Server (LocalDB locally, Azure SQL in Azure).
- **GitHub:**
  - sign-in through `AspNet.Security.OAuth.GitHub`;
  - repo access as a GitHub App: a JWT signed with the app's key, per-installation tokens, and both the REST and GraphQL APIs.
- **Tests:** xUnit; Playwright for the browser tests.

## License

[MIT](LICENSE)
