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

## Roadmap

1. **GitHub sync:** open issues and PRs per repo, via a read-only GitHub App installation, with data cached in the database.
2. **Framework tracking and campaigns:** read target frameworks from each repo, flag out-of-support .NET versions, and create one upgrade task across many projects (e.g. ".NET 11 upgrade") with a progress view. The same scan records where each project keeps its secrets (user-secrets, Key Vault, ...; never the values), with a manual override, so local-secrets projects can be moved to Key Vault through a campaign if there get to be many.
3. **Azure:** App Service, Azure SQL, Key Vault and managed identity, deployed by GitHub Actions; later, webhooks.

## Getting started

See [docs/setup.md](docs/setup.md). In short: create a GitHub App, put its client ID and
secret and your GitHub user ID into user-secrets, then `dotnet run`.

## Tech

ASP.NET Core Blazor (interactive server) · EF Core with SQL Server (LocalDB locally,
Azure SQL in Azure) · `AspNet.Security.OAuth.GitHub` for sign-in · xUnit tests.

## License

[MIT](LICENSE)
