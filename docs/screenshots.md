# Screenshots

These show the app with made-up sample data: four software projects linked to GitHub,
plus a car and a house with repeating tasks. Nothing here is a real repo or person.

## Dashboard

Overdue and upcoming tasks across every project, active projects by area, campaigns in
progress, and a GitHub summary: PRs waiting on your review, repo health, and maintenance
work such as out-of-support .NET.

![Dashboard](images/dashboard.png)

## Projects

Every project with its area, status, linked repo, .NET versions, open issues and pull
requests, and next due task.

![Projects list](images/projects.png)

## A project linked to GitHub

Tasks, then the repo's open issues and pull requests, its health (branch rules, security
alerts, CI), and what the code scan found.

![Project page for a healthy repo](images/project-github.png)

When something needs attention, the project page says what and why: here, no ruleset on
the default branch, open Dependabot alerts, failing CI, and an out-of-support .NET version.

![Project page for a repo with problems](images/project-health.png)

## Tasks

Open tasks from every project, soonest first, filtered by area. The ↻ badge shows how a
task repeats.

![Tasks page](images/tasks.png)

## Repeating tasks

A task can repeat every N days, weeks, months or years, counted from its due date (a
fixed schedule) or from when it's done (movable, like this oil change).

![Editing a repeating task](images/task-repeat.png)

## Prep steps

A task can have prep steps due a set number of days before it, such as ordering a filter
20 days before changing it. They're listed under their task, show up on the Tasks page
and dashboard when due, close when the task is done, and come back each time it repeats.

![A project with prep steps under a repeating task](images/project-prep.png)

## Campaigns

One piece of work across several projects. This .NET 11 upgrade completed itself for the
project whose code scan already shows .NET 11.

![Campaign progress](images/campaign.png)

## Refreshing these images

They're taken by the app itself, in a real browser, with the sample data above and a fake
GitHub API (`tests/ProjectManagerWeb.E2ETests/ScreenshotGenerator.cs`). It needs
Playwright's Chromium, as for the browser tests. From the repo root:

```powershell
$env:SCREENSHOTS_DIR = "$PWD/docs/images"
dotnet test tests/ProjectManagerWeb.E2ETests --filter "Category=Screenshots"
Remove-Item Env:SCREENSHOTS_DIR
```

Without `SCREENSHOTS_DIR` set, the generator does nothing, so it never runs in CI.
