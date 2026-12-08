# ProjectManagerWeb

A personal project tracker built with Blazor on .NET 11. It keeps software projects and
everyday ones (car, home, ...) in one place, each with tasks and due dates. Software
projects can be linked to their GitHub repos.

Sign-in is with GitHub, restricted to the GitHub accounts you list, so you can host it
publicly for yourself.

## What works now (Phase 1)

- **Dashboard:** overdue and due-this-week tasks across every project, plus active projects grouped by area.
- **Projects:** grouped into areas (Software, Car and Home to start), with status, a description and an optional GitHub repo link.
- **Tasks:** due dates, priority and notes; mark done from any list.
- **Areas:** add, rename, reorder and delete.
- **Sign-in:** GitHub only, limited to an allow-list of numeric GitHub user IDs.

## What works now (Phase 2, part 1)

- **GitHub sync** (optional): open issues and pull requests for linked projects, read through a read-only GitHub App and cached in the database. Pages show the cached copy immediately and refresh it in the background when it's older than 15 minutes.
- **Dashboard:** pull requests waiting on your review, PRs open longer than 14 days, Dependabot PR count, and any repos that couldn't be refreshed.
- **Import from GitHub:** create projects from the repos the app is installed on.

## What works now (Phase 2, part 2)

- **Repo health** for each linked repo, on its project page and summarized on the dashboard:
  - **Branch protection:** which ruleset rules apply to the default branch (PR required, status checks, force pushes blocked, ...). Repos whose default branch has no PR rule are flagged. Classic branch protection isn't read.
  - **Security alerts:** open Dependabot (with critical/high count), secret-scanning and code-scanning alerts.
  - **CI:** whether checks pass on the default branch's latest commit, and whether the repo has any workflows.
  - Anything that can't be read (a feature that's off, a missing permission) is shown as unknown with a note saying why, never as "all clear".

## What works now (Phase 3, part 1)

- **Repo scanning:** when a linked repo's default branch gets a new commit, its .NET project files, `Directory.Build.props` and `global.json` are read to find:
  - **Target frameworks**, each checked against Microsoft's own .NET release metadata: supported, ending within 6 months, or out of support (for example, .NET 8 and 9 ended Nov 10, 2026).
  - **The SDK** pinned in `global.json`.
  - **Where secrets live:** user-secrets or Azure Key Vault, detected from `UserSecretsId` and Key Vault packages, with a manual override on the project form. Values are never stored.
  - **Dependabot:** whether `.github/dependabot.yml` exists.
- **Stale projects:** active projects with no pushes in 180 days, or archived on GitHub.
- **Dashboard Maintenance section** with all of the above. The project list shows each project's frameworks.

## Roadmap

1. **GitHub sync and repo health.** Uses a read-only GitHub App installation and caches results in the database.
   - Open issues and PRs per repo.
   - PRs waiting on your review, PRs open longer than a set number of days, and Dependabot PRs piling up.
   - Whether the default branch is protected by a ruleset, and which rules apply (require a PR, require status checks, block force pushes).
   - Open Dependabot, secret-scanning and code-scanning alerts.
   - Whether the last CI run on the default branch passed, and whether the repo has CI at all.
2. **Repo scanning and campaigns.**
   - Read target frameworks from each repo, flag out-of-support .NET versions, and create one upgrade task across many projects (e.g. ".NET 11 upgrade") with a progress view.
   - Record where each project keeps its secrets (user-secrets, Key Vault, ...; never the values), with a manual override, so local-secrets projects can be moved to Key Vault through a campaign if there get to be many.
   - Check whether Dependabot is configured (`.github/dependabot.yml`).
   - Flag stale projects: no commits in a long time, or archived on GitHub but still marked active here.
3. **Azure.** App Service, Azure SQL, Key Vault and managed identity, deployed by GitHub Actions; later, webhooks.

**Later**

- Recurring tasks for things that expire or come due: domain renewals, certificates, expiring tokens, Azure credits, car registration, oil changes.
- Export all projects and tasks as JSON.

## Getting started

See [docs/setup.md](docs/setup.md). In short: create a GitHub App, put its client ID and
secret and your GitHub user ID into user-secrets, then `dotnet run`.

## Tech

ASP.NET Core Blazor (interactive server) · EF Core with SQL Server (LocalDB locally,
Azure SQL in Azure) · `AspNet.Security.OAuth.GitHub` for sign-in · xUnit tests.

## License

[MIT](LICENSE)
