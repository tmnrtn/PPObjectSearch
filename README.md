# Power Platform Object Search

A Windows desktop app (WPF, .NET 10) for keyword-searching the objects in a Power Platform /
Dataverse solution. Connects with interactive OAuth, defaults to the environment's **default
solution**, lists every object with a filterable **Object type** column, and links each name
straight into the maker portal.

## Features

- **OAuth sign-in** (authorization code + PKCE) through the system browser, so existing SSO and
  MFA sessions are reused. Tokens are cached encrypted with DPAPI, so restarts reconnect silently.
- **Environment sidebar** — open as many environments as you like; each is an entry in the sidebar,
  restored on the next launch in the order you left them (`Ctrl+T` new, `Ctrl+W` or the entry's ✕
  to close; drag an entry or use `Ctrl+Shift+PgUp` / `PgDn` to reorder). `Ctrl+B` (or the ‹ at
  its top) folds the sidebar to a 48px rail of icons, each named in its tooltip, giving the screen
  its width back; opening Ask AI in a window narrower than 1440px folds it until Ask AI closes.
- **Browser profile per environment** — right-click an environment and choose **Open links in**
  to pick an Edge or Chrome profile (or the default browser). Maker portal and Power Automate
  links for that environment open there, and so do its sign-in prompts - so each tenant signs in
  in the profile already signed in to it. Saved per environment; a profile that has gone away
  falls back to the default browser.
- **Environment type at a glance** — every environment carries a colour and a badge for its type
  (production, default, sandbox, developer, trial), read from the Power Platform API. An
  environment whose type cannot be read shows as *Unknown*.
- **Light and dark themes** — follows the Windows app theme by default; the sun icon at the bottom
  of the sidebar picks Light or Dark instead.
- **Cross-tenant** — each tab discovers its environment's tenant from the Dataverse 401 challenge
  and holds its own account, so tabs in different tenants work simultaneously. *Switch account*,
  in the account menu at the top right, re-signs a single tab without touching the others.
- **Solution picker** — defaults to the default solution; any visible solution can be selected.
  **+ Solutions** beside it lists other solutions' objects too: tick them and press **Show**. An
  object in several is listed once, and a **Solution** column (and the detail pane) says which of
  them it is in. The tab remembers them, and **Only the picked solution** goes back to one. The
  default solution, which holds everything, always lists alone. Failures' *Only …* filter, the
  entity relationship diagram and solution documentation take every listed solution; deployment
  settings and the readiness check work from the picked one.
  **Refresh** (F5) reads the solution list again, so one imported or created since connecting
  appears, as well as re-reading the chosen solutions' objects.
- **Instant keyword search** — space-separated terms, all of which must match; matched against
  name, display name, schema name, object type, related table, owner and object id.
- **Filters** — type, sub type, managed state and layer, each listing what is present with a count.
  A filter in use is highlighted, and **Clear** resets them all.
- **Favourites, saved searches and recent objects** — star objects (right-click, or the star
  column) and show only them with **Favourites**; **Saved** keeps a search's words and filters under
  a name; **Recent** reopens the details of objects you looked at lately. All per environment, in
  `%LOCALAPPDATA%\PPObjectSearch\library.json`.
- **Name as a maker portal link** — click to open the object in <https://make.powerapps.com>.
- **Detail pane** — the selected object's related table, owner, id and layer state, with buttons to
  open it, see its solutions and dependencies, or copy its name, link or id. **Open in details**
  goes straight to a tab of the details window - Design, Run history or Definition for a flow;
  Columns, Relationships, Forms or Views for a table. A cloud flow shows its last run, and how
  many of its last 20 failed; an environment variable shows its current value. Right-click a row
  for the same copy actions; the pane can be hidden from the toolbar. Select several rows
  (Shift/Ctrl+click) and the menu copies all their names, links or ids - one per line - or copies
  them as a table for Excel, opens details for each, checks their layers or exports just them.
- **Screens as tabs or windows** — object details, Failures, Recent changes, Compare and the app's
  other screens open as tabs across the top of the main window, beside the environment itself. The
  strip is always there; each tab carries the colour of the environment it shows, and a tab of an
  environment other than the one selected reads quieter. Tabs past the strip's width scroll (the
  wheel scrolls them), and the list button at its end names every open screen. `Ctrl+Tab` and
  `Ctrl+Shift+Tab` move along the strip. Each tab's **Open in a new window** button pops it out
  into a window of its own, and that window's title-bar button moves it back. `Ctrl+W` closes the
  tab showing (or, with the environment showing, the environment's tab); a middle-click closes any
  tab. To open every screen
  in its own window instead, choose **Open screens in › New windows** from the settings menu at the
  foot of the sidebar. Screen windows are not tied to the main window, so either can be in front,
  and they close when the main window closes.
- **Object details** (*Open details*, or double-click a row) — solutions, layers and dependencies for
  any object, with the type's own tabs first. Each one names the environment it came from. Open
  as many as you like: as windows, each opens a step down and right from the last, and **Close all
  details** (`Ctrl+Shift+W`) closes them together, tabs and windows alike. By type, details also show:
  - **Cloud flows**: whether the flow is on, a link to it in Power Automate, recent run history
    (Dataverse's, plus runs still in progress or just finished from Power Automate), with each
    run's error and a link to the run (the latest 100 from Dataverse and 50 live by default; the
    boxes above the list read more or fewer while that window is open), and the flow's JSON
    definition to copy or save. **Design** draws the flow
    as the designer does, read-only: trigger, steps in run-after order, parallel branches side by
    side, and conditions, switches, loops and scopes that collapse. Where a step runs after
    something other than plain success, its connector is dashed red and shows the outcomes it
    waits on (Succeeded, Failed, Timed out, Skipped); search finds a step by name, type,
    connector or condition, and selecting one shows its JSON. A "Run a child flow" step names
    the flow it calls. **Export ▾ › As Mermaid** copies the flow as a Mermaid flowchart for a wiki,
    README or pull request. Find a step steps through its matches with Enter and Shift+Enter (or
    the ‹ › beside it), and **Fit** zooms the whole flow into view. Double-click a run in Run history (or **Show on diagram**)
    to draw that run over the design, read step by step from the Power Automate API: each step's
    outcome and duration, skipped and unreached steps faded, loops with their iteration count,
    and the first failure selected with its error. The run gets a band of its own under the
    design's toolbar, tinted by how it ended, with **Older run** and **Newer run**, **First
    failure** and **Next failure**, **Export run** and **Clear run**. A step
    inside a loop lists its iterations, each with its outcome dot - in a failed run the first
    failed iteration is picked and scrolled to, and **Failed only** lists just the failures. A
    failed step or iteration whose error is only a code (a connector's BadRequest) has the reason
    read from its outputs. Otherwise a step's **Inputs** and **Outputs** are fetched only when asked
    for, and saved only when you export them. On a "Run a child flow" step, **Open child run** opens the child flow
    with the run that step started drawn on its diagram - in a loop, the iteration picked, else
    the last. **Export** on the run saves it as JSON to analyse elsewhere: each step in design
    order with its container and branch, status, times and error, and every iteration of a step
    in a loop - optionally with every step's and iteration's inputs and outputs, read one by one
    (a large run takes a while, and they can hold sensitive data). Run details are
    kept for about 28 days, and need you to own or co-own the flow (or be an environment admin).
  - **Classic workflows**: recent system jobs and their errors - the latest 100, or as many as asked for.
  - **Plug-in assemblies, types and steps**: the plug-in trace log, with trace text and exceptions
    (and a warning when tracing is switched off).
  - **Web resources**: the decoded source of scripts, HTML, CSS, XML, SVG and RESX files, with
    syntax highlighting in both themes, line numbers and Ctrl+F search. Very large or minified
    files are shown as plain text, since highlighting them would make the viewer crawl.
  - **Plug-in assemblies, types and steps** also get an **App Insights** tab where the environment
    has an [Application Insights](#application-insights) resource chosen.
  - **Environment variables**: the current value in this environment, the default, and which applies.
  - **Tables**: their columns, relationships, keys, forms and views; Dataverse's stored row count
    (refreshed about daily) as soon as the window opens, and an exact, current **Count rows** -
    one aggregate request up to 50,000 rows, a search for the last page of 5,000 beyond that.
- **Entity relationship diagram** (*Solution tools*) — the tables of one or more solutions with
  the lookups and many-to-many relationships between them, saved as SVG, PNG or Mermaid. See
  [Entity relationship diagram](#entity-relationship-diagram).
- **Failures** (in the sidebar, under the selected environment) — cloud flow runs, classic
  workflow jobs and plug-in trace log entries that ended in error over a period, with the trend,
  each failing component and its errors grouped, optionally narrowed to the solution on screen.
  Opening a failure finds its flow, workflow or plug-in in the loaded list, or else reads it from
  the environment, so it opens whichever solution is on screen.
  With an [Application Insights](#application-insights) resource chosen, the failed plug-ins,
  failed requests and exceptions it holds join them as a fourth source.
- **Solution history** (in the sidebar, under the selected environment) — every import, upgrade,
  uninstall and export in an environment, with the error for any that failed. **Import log** on
  a row opens that import's log (`importjob.data`) as a grid: each component's type, result
  (success, warning, failure), error and timing - filtered to failures and warnings when there are
  any. Double-click a component in the loaded list to open it; **Copy failures as Markdown** and
  **Save raw XML…** are on the toolbar. An import still running shows its progress, refreshed every
  five seconds, until its log is ready.
- **Table data** (in the sidebar) — a read-only, filterable look at the rows of one table, for
  checking reference and config data, with lookups and related rows to follow, each row's audit
  history, and export to CSV or Markdown. See [Table data](#table-data).
- **Audit a row** (in the sidebar, or paste into the command palette) — a quick audit check of any
  row from a link to it, or its table and id. See [Audit a row](#audit-a-row).
- **Reference data comparison** — diff the *rows* of chosen tables between two environments, keyed
  on the primary key, an alternate key or columns you pick. Saved as named configurations.
- **Reconcile differences** — write selected rows from the source into the target. Production
  environments are refused unless explicitly allowlisted, and deleting needs its own confirmation.
- **Table settings** — audit, change tracking, Synapse Link and Dataverse search, table by table
  across environments, with column-level audit gaps, link sync state and the search index. See
  [Table settings](#table-settings).
- **Environment admin** (in the sidebar, under the selected environment) — read-only views of
  users, teams, security roles, mailboxes, queues and plug-in registrations. See
  [Environment admin](#environment-admin).
- **Changes** (in the sidebar, under the selected environment, tagged WRITES) — sync an Entra group team with its Entra (RBAC)
  group, and make a queue's members match a team's. Every change is previewed and confirmed first,
  under the same production guard.
- **Ask AI** (`Ctrl+Shift+I`, or **Ask AI** at the end of the tab strip) — ask questions about the
  screen you're on, answered beside it, through your Claude subscription (via Claude Code), a
  Claude API key, OpenRouter or a local Ollama. Production environments start with it off; each
  environment can be switched on or off. See [AI assistant](#ai-assistant).

## Install

Run `PPObjectSearch-Setup.exe` from the
[latest release](https://github.com/tmnrtn/PPObjectSearch/releases/latest). It installs the app and
`ppos.exe` (the [command line](#command-line-ppos)) for you alone, in
`%LOCALAPPDATA%\Programs\PPObjectSearch` with no admin rights needed, or for all users if you
choose that on its first page. It adds a Start menu shortcut, optionally a desktop one, and puts
`ppos` on your `PATH`. Running a newer installer upgrades in place; uninstall from **Settings >
Apps**. Your settings and logs in `%LOCALAPPDATA%\PPObjectSearch` are kept either way. For an
unattended install, run `PPObjectSearch-Setup.exe /SILENT` (`/VERYSILENT` for no window at all).

Or download `PPObjectSearch.exe` and `ppos.exe` from the same release and run them as they are. Each
is a single self-contained exe: nothing to install, and no .NET needed.

Or, once the packages are accepted into the winget repository, install with winget:

```powershell
winget install TomNorton.PPObjectSearch
winget install TomNorton.PPObjectSearch.CLI
```

The second installs `ppos`. Both are portable installs: winget puts the exe on your `PATH`, so you
start the app by running `PPObjectSearch`, but adds no Start menu shortcut. `winget upgrade`
updates them; the app's own [update check](#updates) only points at the new release.

## Build and run

```powershell
dotnet build
dotnet run
```

Produces `bin\Debug\net10.0-windows\PPObjectSearch.exe`. To publish a single self-contained exe
that runs without .NET installed:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:NuGetLockFilePath=obj/publish.packages.lock.json -o publish
```

To build the installer as well, publish `tools/ppos/ppos.csproj` the same way, copy its `ppos.exe`
into `publish`, and compile `packaging/installer/PPObjectSearch.iss` with
[Inno Setup 6](https://jrsoftware.org/isinfo.php). It writes `publish\PPObjectSearch-Setup.exe`:

```powershell
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=1.2.3 packaging\installer\PPObjectSearch.iss
```

## Tests

```powershell
dotnet test tests/PPObjectSearch.Tests
```

xUnit tests for everything that can run without a live tenant: diffing, comparison and
reconcile planning, maker portal links, the environment-type probe and the production guard,
the membership planners and the confirmation window's gating, and the Dataverse and Graph
clients' requests. The HTTP clients are exercised against an in-memory fake
(`tests/PPObjectSearch.Tests/Infrastructure`), so no test touches the network. The XAML is checked
too: every resource a view uses must be defined, and the light and dark themes must define the
same keys. CI reports line and branch coverage on each run's summary page. The release
workflow runs them before publishing.

Each push to main is also analysed on the self-hosted SonarQube server
(`.github/workflows/sonarqube.yml`), with test results and coverage. The workflow runs
`tools/sonar.ps1`, which can be run locally too, taking the server's address and token from
`sonar.env`, with the token read from 1Password:

```powershell
op run --env-file sonar.env -- pwsh tools/sonar.ps1
```

CI needs the same two values as the repository secrets `SONAR_HOST_URL` and `SONAR_TOKEN`:

```powershell
gh secret set SONAR_HOST_URL --body https://sq.tmnrtn.com
op read op://Homelab/sonarqube/SONAR_TOKEN | gh secret set SONAR_TOKEN
```

## Command line (ppos)

`ppos.exe`, released beside the app, runs the read-only checks a pipeline wants before promoting a
release. Nothing it does writes to an environment - reconciling is only ever offered in the window.

```text
ppos diff --solution <name> --left <url> --right <url> [--format md|csv|json] [--out <file>]
ppos compare-data --config <name> --source <url> --target <url> [--out <file.csv>]
ppos readiness --solution <name> --source <url> --target <url> [--out <file.md>] [--fail-on blocker|warning]
```

- **diff** - the solution's components missing from either environment (matched by id, then type
  and name).
- **compare-data** - a saved reference-data comparison from `settings.json`, differences as CSV.
- **readiness** - the [readiness check](#readiness-check) as Markdown.

Exit codes: `0` nothing found, `1` differences or blockers found, `2` usage error, `3` the run
failed - so a pipeline step fails exactly when there is something to look at. Progress and the
summary go to standard error; the report goes to standard output or `--out`.

To run unattended, sign in as an app registration: set `PPOS_TENANT_ID`, `PPOS_CLIENT_ID` and
`PPOS_CLIENT_SECRET` - or `PPOS_CLIENT_CERTIFICATE` (a `.pfx` path) with
`PPOS_CLIENT_CERTIFICATE_PASSWORD`. The app user needs read access in each environment. Without
them, `ppos` uses the account signed in to the app, opening a browser if it must.

## Releases

`.github/workflows/release.yml` builds that same single-file exe, and `ppos.exe`, on
`windows-latest`, then wraps both in the installer with the Inno Setup the runner comes with. Push
a tag to cut a release:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The exes and the installer are attached to the GitHub release, each with a `.sha256` checksum and a
build provenance attestation (`gh attestation verify PPObjectSearch-Setup.exe --repo
tmnrtn/PPObjectSearch`), with notes
generated from the commits. Package versions are pinned and recorded in `packages.lock.json`;
CI restores in locked mode, and Dependabot proposes updates as pull requests. Running the
workflow manually from the Actions tab instead just uploads them as a build artifact.

Once SignPath is set up, the exes and the installer are Authenticode-signed before the checksums
are taken: a tag waits for the signing requests to be approved in SignPath, and a manual run is
signed with SignPath's test certificate. Until then they are built unsigned. See the
[code signing policy](#code-signing-policy) and [packaging/signpath](packaging/signpath/README.md).

With a `WINGET_TOKEN` secret, a tag also opens pull requests on the winget repository that move
both winget packages to the new version - see [packaging/winget](packaging/winget/README.md).

## Code signing policy

Free code signing provided by [SignPath.io](https://signpath.io), certificate by
[SignPath Foundation](https://signpath.org).

Only the files the [release workflow](.github/workflows/release.yml) builds from this repository
on GitHub's own runners are signed: `PPObjectSearch.exe`, `ppos.exe` and `PPObjectSearch-Setup.exe`.
Each release is signed only after it is approved in SignPath.

Team roles:

- Committers and reviewers: [Tom Norton](https://github.com/tmnrtn). Pull requests from anyone
  else are reviewed before they are merged.
- Approvers: [Tom Norton](https://github.com/tmnrtn).

Privacy policy: this program will not transfer any information to other networked systems unless
specifically requested by the user or the person installing or operating it, with one exception:
once a day it asks GitHub's API for the latest release, which can be turned off (see
[Updates](#updates)). Everything else it sends goes to the Microsoft services you sign in to -
Microsoft Entra ID, Dataverse, Microsoft Graph, Power Automate and the Power Platform API - for the
environments you choose. Those services' handling of data is covered by the
[Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement), and GitHub's by the
[GitHub General Privacy Statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).

## Usage

1. Paste the environment URL (e.g. `https://contoso.crm11.dynamics.com`) and press **Connect**.
2. Sign in in the browser window that opens.
3. The default solution loads automatically. Type keywords in **Search** and/or pick an
   **Object type** to narrow the list.
4. Click an object's name to open it in the maker portal.

**Ctrl+K** opens the command palette: type a few letters of any command - every sidebar, toolbar
and admin action, scoped to the current environment - a connected environment to switch to, a
recent object or saved search, or (from two letters) any object in the list to open its details.
Letters match in order, word starts first, so `cmpd` finds *Compare data*. Each command shows its
shortcut. ↑/↓ choose, Enter runs, Esc closes. Paste a link to a row, or type a table and a row id
(`account 0f6a…`), and the first result is that row's [audit history](#audit-a-row).

**F5** refreshes whatever screen is showing - the search list, an object's details, Environment
admin's tab, a log or a report - as its **Refresh (F5)** button does, and the status bar says
what was read. On Compare objects and Compare data, F5 compares.

**Enter** opens a row wherever a double-click does: the search list (the details of every selected
row), Compare objects, Removal impact, an import in Solution history (its Import log), a table in
Compare data (its settings), and Search all environments, which opens the object's details from
the tab it was found in.

Every screen's **Export ▾** has a **Copy** group - **Rows as table** puts the rows shown on the
clipboard, tab-separated with a header, to paste into a spreadsheet, email or chat - and a
**Save** group (CSV, or Markdown where a screen offers it). What was exported, or why it could
not be, goes in the status bar.

A list with nothing in it says why: *Reading…* while it reads, the reason with **Retry** and
**Copy error** when the read failed, and only then that there is nothing to show - so Failures
never says *No failures* about a read that did not happen. Where a filter hides rows that would
otherwise show - Recent changes' *Unmanaged only*, Readiness's severity toggles, Table settings'
*Findings only*, Add tables' *Hide managed tables* - a notice above the list says how many, with
**Show them**. Search boxes and filters wrap to a second line in a narrow window rather than being
cut off. Buttons that open the browser end in ↗. In a definition or layer diff, a changed line
carries − or + in the gutter as well as its colour, and the status bar counts the changes.

## How objects are read

The object list comes from the `msdyn_solutioncomponentsummary` virtual table — the same source
the maker portal's own solution object list uses — so display names, schema names and component
type labels all arrive in a single paged query. The whole solution is loaded once, then searching
and filtering happen in memory, which keeps typing instant even on the default solution of a large
environment.

## Comparing reference data

**Compare data** (`Ctrl+Shift+D`) diffs the rows of chosen tables between two connected
environments — currencies, categories, configuration tables, anything whose *contents* are part of
the solution rather than just its shape. It is read-only: nothing is ever written to either
environment.

1. Pick a **source** and a **target** from the connected tabs.
2. **+ Add** lists every table in the source environment. Tick the ones to check. To see only
   the tables a release carries, pick a solution under **Solution**, from the source or the
   target (**In**). A table in a target solution that the source does not have is counted
   below the list rather than shown.
3. **Settings…** on a table (or double-click it) decides how it is compared:
   - **What identifies a row** — the primary key, one of the table's alternate keys, or columns you
     pick. Primary keys only agree between environments where the rows were *deployed*; rows built
     separately in each environment carry different ids, so an alternate key or a natural key
     column is usually the right choice.
   - **Row filter** — an optional OData `$filter` (e.g. `statecode eq 0`), applied to both sides.
   - **Columns to compare** — every readable column, minus the primary id and the
     created/modified/owner housekeeping columns, which differ for every deployed row and would
     bury the real differences. **Defaults** puts that back. Wherever a money column is compared
     the row's currency (`transactioncurrencyid`) is compared and written with it, even if it was
     excluded - 100 EUR is not 100 USD.
4. **Compare**. Each row lands as *only in source*, *only in target*, *values differ* or *match*,
   and selecting one shows its differing columns side by side (untick **Differences only** to see
   every compared column). The filter above the grid switches between the statuses, and each
   table in the list shows how many of its rows differ.

**Export ▾** copies the rows as a table, or saves one line per differing column — table, key,
name, status, column, and each environment's value — as CSV, so the output can be sorted and
filtered outside the app. *Only in source* is green and *only in target* red, as Reconcile shows
them as creates and deletes. **Reconcile N rows…** sits beside *Change in {target} · WRITES*. A
configuration is saved under a **Name**; a name already taken is said in the dialog, which stays
open. In a table's settings, Space ticks or unticks **Compare** on the selected columns.

Some details worth knowing:

- **Lookups are matched on their label, not their id**, because the id behind a lookup only agrees
  where the target row was deployed. Untick **Match lookups by name** (under **Options**) to compare the raw ids
  instead; the result is re-judged from rows already read, without asking either environment again.
- **Columns are intersected across both environments.** A column that exists only in the source
  would make the target's query fail outright, so it is left out and reported in the warnings.
- **Values are normalised per column type** before comparing, so `1.0000` against `1.0`, or the
  same instant written with a different UTC offset, is not reported as a difference. Text is
  compared and written exactly, whitespace included, so a change of case or a trailing
  space *is* a difference.
- **Anything that makes the result partial is said out loud** in the warnings strip: a table
  missing from one side, a non-unique key, a column that exists on one side only, or a table that
  hit the row cap. A truncated table reports every unread row as missing, so the cap matters —
  raise it or add a filter. Rows are read in id order, so both environments stop at the same
  place, and reconciling will not create or delete a row whose absence could just mean it was
  not read, nor write a row whose key is not unique.

Configurations are saved by name into `settings.json` (below) and picked from the dropdown, so a
data set worth checking regularly is set up once. An amber dot on **Save** means there are unsaved
changes; **⋯** beside it holds New, Rename and Delete.

## Reconciling differences

Tick rows in the results grid — or select them, one or a range with `Shift`/`Ctrl` — and
**Reconcile N rows…** writes them from the source into the target. This is the only part of the
app that changes anything.

Three actions, each a card you switch on or off (rows for an action that is off stay listed,
faded, and are never written):

| Row status | Action | On by default |
|---|---|---|
| Only in source | **Create** it in the target, reusing the source's id | Yes |
| Values differ | **Update** the target row | Yes |
| Only in target | **Delete** it from the target | **No** |

Nothing is written until **Apply**. Deleting is off to begin with, and turning it on adds a
separate acknowledgement naming how many rows will go — Dataverse deletes cannot be undone.

- **Only the columns you compared are written.** A column excluded from the comparison cannot be
  changed by reconciling, and an update writes only the columns that actually differ.
- **Created rows keep the source's id**, so the two environments converge on one id and later
  comparisons match on the primary key. A create is a POST, never an upsert, so an id already in
  use fails that row rather than overwriting whatever holds it.
- **Lookups are resolved by name** against the target: the label the source showed is looked up in
  the table the lookup actually points at. If nothing matches, or several rows do, that record is
  abandoned with the reason — a reference row written with a missing or guessed reference is worse
  than one not written. Where a name is shared, the row the source points at is used if the
  target has it under that name (a row deployed from the source keeps its id); failing that, the
  one active row of that name, if only one is. With **Match lookups by name** unticked, a lookup is bound by its id instead, once that row
  is found in the target.
- **Rows are written parents first.** Creates and updates go table by table, a table before the
  tables that point at it (and, in a table that points at itself, a parent before its children),
  and a row written earlier in the run resolves the lookups of the rows after it. Deletes go
  last, children first, both table by table and within a table that points at itself, read from
  the target rows being deleted. Tables that point at each other are written in the order found;
  **Retry failed** picks up a row whose reference had not been written yet.
- **Read-only columns are left out**, not failed on. Calculated and rollup columns read like any
  other but Dataverse refuses them on write, so they are skipped and named in the result.
- **A row changed since the comparison is not overwritten.** Updates and deletes carry the
  version of the target row that was compared (`If-Match`), so a row someone edited or removed in
  the meantime fails with a note to compare again instead of losing their change.
- Rows are written one at a time and each reports its own result, so a failure part-way through
  leaves the successful rows written and says exactly which ones did not go. Stopping a run does
  not roll anything back.

After a run the comparison is re-read automatically, so the grid shows what is now true rather
than what was true before the writes.

### Run log, plan export and undo

- **Every write is recorded** in a run log: one JSON line per write under
  `%LOCALAPPDATA%\PPObjectSearch\writes\`, one file per run, with the time, the signed-in account,
  the environment, the table, row id and action, the columns, what was sent, the outcome, and
  how to reverse it. **Open run log** shows the file. The membership windows record each add and
  remove the same way.
- **The target row is copied before every update or delete.** The copy goes in the run log; a
  row that cannot be read first is not written.
- **Undo run…** reverses what the window wrote, newest first: deleted rows are re-created with
  their original id from every column the target accepts on a create (and set back to inactive
  where they were), updated columns are set back to what they held, and created rows are
  deleted. Rows Dataverse removed through cascading relationships are not restored, and edits
  made to the same columns since the run are overwritten. It asks first, in the same
  confirmation as every other write, with a count of each kind of write it will reverse.
  **Stop after this change** ends an undo between steps: the status says how many changes are
  still in place, those rows read *Still in place*, and **Undo run…** can be run again for them.
  An undo that fails says so on its row. On production, or an environment of unknown type, the
  apply button names the environment: *Apply 12 changes to Contoso Prod*.
- **What else a delete reaches is counted first.** Switching Delete on reads the table's
  relationships and counts the rows that point at the ones being deleted: those Dataverse would
  delete with them (cascade), those that would make the delete fail (restrict), and those that
  would lose their reference (remove link). The counts appear above the delete acknowledgement,
  a line each - cascades in red, blocks in amber - and it cannot be ticked until they are in.
- **Columns can be left out of one run.** The *Columns* list under the action cards names every
  column the run would write; unticking one leaves it out of this run only, without changing the
  saved configuration. An update with nothing left to write is skipped. Key columns are always
  written.
- **Export plan…** saves the planned changes as CSV - one line per changed column - so they can be
  reviewed or attached to a change ticket before anything is applied.

### The production guard

**Writing to a production environment is refused unless that environment is named in
`AllowProductionWrites`.** The environment type comes from the Power Platform API — Dataverse
itself does not carry its own SKU — and the guard fails closed:

- **Sandbox, developer and trial** environments are writable with no configuration.
- **Production** is refused unless allowlisted.
- **The tenant's default environment** is refused on the same terms. It is not labelled
  production, but everyone in the tenant is in it.
- **An environment whose type could not be read** is refused on the same terms too. Not knowing is
  not the same as knowing it is safe, so an unreachable API, a missing consent or an unrecognised
  SKU all land on "blocked".

Each entry clears exactly the one environment it names — matched on host, so the scheme and a
trailing slash do not matter, but there are no wildcards and no suffix matching.

To allow writes to an environment, right-click it in the sidebar and choose **Allow writes to this
environment…**. It is only offered where the guard applies, and it asks first, naming the
environment, its type and what writes it unlocks; for production, or an environment whose type
could not be read, an acknowledgement has to be ticked before **Allow writes** is enabled. An allowlisted environment carries an amber
unlock icon in the sidebar, and **Stop allowing writes** on the same menu takes it off the list
again. Open windows pick the change up at their next preview. The list can also be edited by hand
(close the app first — it rewrites `settings.json` from memory):

```jsonc
"AllowProductionWrites": [
  "https://contoso.crm11.dynamics.com"
]
```

The reconcile window always states which environment it is writing to, what type it is, and
whether the guard cleared it — in green when it did, in red when it did not, with **Apply**
unavailable.

The type check needs a Power Platform API token for the signed-in account. It is only ever
requested silently, so this never opens a sign-in window on its own; where no token is to be had,
the environment simply reads as unknown and is guarded.

## Environment admin

**Users**, **Teams**, **Security roles**, **Mailboxes**, **Queues** and **Plug-ins** in the sidebar,
under the selected environment, open one window with a tab for each. It only reads. Each tab reads the first
time it is opened, and links move between them: a user's role opens it on the Security roles tab,
a user's team on the Teams tab, a team's member on the Users tab, a role's holder on the Users or
Teams tab, a queue's mailbox on the Mailboxes tab, a mailbox's owner on the Users or Queues tab. **Back** and
**Forward** (Alt+Left / Alt+Right, or the mouse's back and forward buttons) retrace those links.
**Export ▾** in the header copies the tab showing - users, teams, roles, mailboxes, queues or
plug-in steps, as its filters leave it - as a table to paste (**Rows as table**), or saves it as
CSV. Each tab's search box comes first in its toolbar; in a narrow window the filters wrap to a
second row below it rather than running off the edge.

- **Users** — every user, searchable by name, email, UPN, title, Entra object id, an
  application user's app (client) id or user id, filtered by user type (application user, or the
  access mode: Read-Write, Administrative, Non-interactive...), business unit, licence and status
  (enabled users by default; when a search or the licence filter also matches users the status
  hides, a notice above the list says how many, with **Show them**). **Licence** reads every person's licences from Entra the first time it
  is opened, and lists each licence they hold with how many hold it. Tick some, then choose under
  the list to *show people who hold* **none**, **any** or **all** of them: tick the licences that
  let someone use the environment (Power Apps Premium, a Dynamics 365 app…) with **none** to find
  the people who lack one, or a set with **any** or **all** to find who holds them. With nothing
  ticked the filter reads *Licence: all users*. Dataverse's own licence flag (the pane's
  **Licence type**) cannot tell who lacks a licence - free and Microsoft 365 licences carry a
  Dataverse plan, so it counts their holders as licensed.
  Application users need no licence and are left out, as is anyone whose licences could not be
  read; **Export** adds each user's Entra licences once they are read. A user shows their
  business unit, title, licence type and last sign-in, **Copy id ▾** (their Entra object id, user
  id or app id), then four tabs. **Access** lists their security roles,
  direct and through each team, each in the business unit it is held in, and below them their
  field security profiles (direct and through teams - access to secured columns, which roles do
  not grant). **Membership** lists their Dataverse teams, and below them the Entra groups they are
  in, directly or through a nested group, with each group's type and the group team linked to it
  in this environment, if any (a link to it on the Teams tab); the groups are read from Microsoft
  Graph only once the tab is opened. Selecting a group team there offers **Entra team sync…** at
  the pane's foot, marked *WRITES*. **Licences** lists the user's licences in Entra, directly or
  through a group, with the service plans each switches on - also read from Graph only once
  opened. **Details** holds the rest of the record - email, created date, the mailbox's approval
  and test result, and every id - each value copied on click. **Last sign-in** comes from the audit log - the latest *User Access via Web* entry, so
  integrations and background jobs running as the user (*via Web Services*) do not count - and
  says *Not audited* where the environment does not log user access. **Effective access…** opens
  Security lookup on the user's effective access.
- **Teams** — every team, searchable, filtered by type (owner, access, Entra group) and business
  unit. A team shows its business unit, administrator, default queue, email, Entra group and
  membership type, whether it is a business unit's default team, and then its members (with
  their status), the security roles every member holds through it, and its field security
  profiles. An Entra group team opens straight in Entra team sync.
- **Open in Power Apps ↗** (on a selected user or team) opens their record in the environment, in
  the browser, where **Manage Roles** assigns their security roles - Environment admin itself
  only reads.
- **Owned records…** (on a selected user or team) counts the rows that user or team owns, in
  every table with an owner, in a window of its own: the tables they own rows in, largest first,
  each opening in Table data filtered to those rows, and exportable to CSV. Only rows owned
  directly count - a user's share of what their teams own is not theirs - and only rows the
  signed-in account can read. A table that cannot be counted (no read privilege, say) is listed
  with why, so a short list is never taken for a complete one. Past 50,000 rows a table is
  counted by pages, as Table data's row count does. Its **Depends on them** tab lists what
  depends on them and needs handing over before their account goes: the flows, workflows,
  connection references and canvas apps they own; and, for a user, the connections they made
  (with each one's status), the connection references bound to those connections and the cloud
  flows that use them - through a reference or embedded - whoever owns them, the plug-in steps
  that run as them and the teams they administer. Anything already off, disabled or failing is
  shown in red, and each flow, reference, step or app opens in its details (**Open →**, Enter or a double-click). The status bar counts the tab showing. Every connection is
  checked through the admin route; without admin rights only the connections shared with the
  signed-in account are, and the tab says so.
- **Security roles** — each role once, at the business unit it is defined in. A role shows its
  privileges as the role editor lays them out (a row per table, Create to Share, each with its
  reach: User, BU, Parent, Org), its other privileges (Export to Excel, Bulk delete...), and the
  users and teams holding it in any business unit.
- **Mailboxes** — filtered by owner (users, queues), approval and test result. A mailbox shows its
  approval (and the Exchange admin's), incoming, outgoing and appointment status and delivery
  method, whether each is enabled, when it was last tested, and its email server profile. The
  test result counts only the directions the mailbox delivers.
- **Queues** — public or private, active by default. A queue shows its owner, business unit, item
  count, email settings (which email it converts, unsolicited email, delivery, approval), its
  mailbox's approval and test result, and its members.
- **Plug-ins** — plug-in assemblies, their types, steps and images, as the Plug-in Registration
  Tool lists them, with webhooks and Service Bus or Event Hub endpoints and their steps after
  them. **Group by** in the tree's header, set to **Table** or **Message**, rearranges the tree to show everything that runs on each table
  (or message), in the order it runs: stage, then execution order. Dataverse's and Microsoft's own
  assemblies and steps are not read at first: the tab opens by reading just the other assemblies
  and their types, steps and images, which is quick, while Microsoft's run to tens of thousands of
  rows where Dynamics 365 apps are installed. A notice above the tree says so, with **Read
  Microsoft's too**; once they are read, **Include Microsoft's** shows or hides them. **Enabled** and **Disabled**
  narrow the steps, and the search finds a step by name, message, table, filtering or image
  column, plug-in type or assembly. A step shows its message, primary and secondary table, stage,
  execution mode and order, deployment, what handles it, who it runs as (a link to the user on the
  Users tab, or the calling user), whether a successful async job is deleted, whether it has a
  secure configuration (the value itself is not shown), its unsecure configuration, its filtering
  columns and its images - each with its type, entity alias, message property and columns. An
  Update step with no filtering columns, which runs on every save, and an image of every column
  are marked with a warning. An assembly shows its version, culture, public key token, isolation
  mode, location and package; a type its assembly, friendly name and workflow activity group.
  **Open details →** (or Enter, or a double-click on a step) opens an assembly, type or step in its details window, with the plug-in trace
  log. Export saves the steps shown, one row each, with their images.

### Security lookup

**Security lookup** (sidebar, under the admin views) answers the questions the role editor does
not. Read-only, and each view exports to CSV:

- **Who can…** - pick a privilege (Create, Read, Write, Delete, Append, Append to, Assign, Share)
  and a table: every role that grants it and how far, then every user and team holding those
  roles, once each, with the widest depth and every path ("Sales Manager via team EMEA in Sales").
- **Effective access** - a user's privileges across every role they hold, directly and through
  their teams: the widest depth per table and action, with the roles that grant it on hover.
  Business unit and Parent access reaches from the business unit each role is held in - the
  user's own for a role assigned to them (or another, with modernized business units), the
  team's for a role held through a team - so the hover names the units ("Business unit - records
  in each of Probation North and Sales", then "Basic User via team Probation North in Probation
  North"), and a line under the user picker lists every unit their roles are held in ("Roles held
  in Sales (their own) and Probation North (team Probation North)"). User access through a team
  names the team, whose records it covers; Organization access needs no unit. The CSV export names
  the units in each Business unit and Parent cell ("Business unit (Probation North; Sales)").
- **Secured column** - the field security profiles that grant read, create or update on a column,
  and the users and teams holding each.
- **Compare roles** - two roles side by side, or the same role in two connected environments
  ("dev has Organization delete, prod has Business unit"), listing only what differs.

## Admin tools

**Entra team sync…** and **Queue membership sync…**, under *Changes* (marked *WRITES*) in the sidebar under the
selected environment, are two membership tools. An environment allowed writes shows **Writes
allowed** in the header of every window opened from it. Both only read until you ask
for a preview of changes; nothing is written until you confirm it in a separate window that lists
every user affected, states which environment it is writing to, and applies the
[production guard](#the-production-guard). Removing anyone needs its own acknowledgement.

### Entra team sync

Pick a team linked to an Entra group (AAD security or Office group team). The team's members are
read from Dataverse and the group's from Microsoft Graph — *transitively*, because group teams
honour nested groups — and matched on Entra object id, falling back to UPN. Each person is
**Both**, **Team only** or **Group only**.

Dataverse syncs group teams lazily, when a user signs in, so some difference is normal: *group
only* is usually someone who has not used the environment since joining; *team only* is usually
someone removed from the group but not yet re-synced.

- **Sync from Entra…** previews Dataverse's own `SyncGroupMembersToTeam`: who it is expected to
  remove, and which group-only users it can add — only those who already have a Dataverse user
  record. Dataverse decides the actual changes, so after the run the team is read again and each
  row says whether its change landed. Unavailable when the group cannot be found in Entra, since a
  sync against a missing group could empty the team.
- **Diagnose** explains both kinds of difference. For each team-only user it asks Entra — by
  object id, then UPN, then whether Entra itself calls them a member — why they were left behind.
  For each group-only user it looks up their Dataverse user, by object id and then UPN, to say why
  the sync has not added them: disabled in Entra, excluded by the team's membership type, no
  Dataverse user, a user linked to a different Entra id, a disabled user, or one the sync should add.
- **Pull in group members…** provisions group-only users who have no Dataverse user, or a disabled
  one, by making a WhoAmI request as each of them (the `CallerObjectId` header). That triggers
  Dataverse's just-in-time user sync, the same as their own first sign-in. It needs the *Act on
  Behalf of Another User* privilege (Delegate role, or System Administrator). Afterwards
  `SyncGroupMembersToTeam` runs so they join the team — but only if the team has nobody the sync
  would remove; otherwise use **Sync from Entra…**, whose preview shows its removals. Users
  without a licence, or outside the environment's security group, still will not be added.
- **Copy provisioning script** copies an `Add-AdminPowerAppsSyncUser` PowerShell script for every
  group-only user who needs provisioning, for a Power Platform admin to run.
- **Remove leftovers…** removes team-only users one at a time. Users deleted or disabled in
  Entra, or whose Entra object id is stale — the ones the sync does not remove — are ticked. Other
  categories are listed unticked; anyone Entra says *is* a member, or who could not be checked, is
  never offered.

Graph is called as the tab's signed-in account, in the environment's tenant. The default client
is pre-consented; with your own `ClientId`, grant it `GroupMember.Read.All` and `User.Read.All`
delegated permissions. The Users tab's **Licence** filter, and its **Licences** and **Membership** tabs, need `User.Read.All` too.

### Queue membership sync

Pick a team and a queue, then **Preview**. Team members missing from the queue are **added**;
queue members not in the team are **removed**. Disabled users and application users in the team
are not added. Application users in the queue are listed for removal but unticked, since they are
often there for automation. Tick **Additive only** to never remove anyone: queue members who are
not in the team are then shown as *kept*, and only additions go to the confirmation. Users are
added and removed one at a time with a direct associate on
the queue membership relationship, and each reports its own result; afterwards the preview is
read again. **Undo run…** then reverses the run - adding back who it removed and removing who it
added - after the same confirmation as every other write, and stops between steps like
Reconcile's. **Apply N changes…** opens a dialog of the same name (*Apply changes (add only)* with
Additive only), and **Retry failed** runs the changes that failed again. Entra team sync's
dialogs are named for their buttons too, and it has one **Refresh (F5)** in its header.

## Where is this used? (search inside definitions)

The search box matches metadata - names, types, owners. **Search inside** (`Ctrl+Shift+U`, on the
toolbar) answers a different question: *what refers to column `contoso_status`, variable
`contoso_ApiUrl` or connector `shared_sql`?* It searches the bodies of the components in the
loaded list:

- cloud flow definitions (`clientdata`) and classic workflow / business rule XAML;
- text web resources (scripts, HTML, CSS, XML, SVG, RESX), decoded;
- form XML, view FetchXML and layout XML, sitemap XML;
- plug-in step filtering attributes and unsecure configuration.

Each hit shows the component, which body and line, and the line around the match with the match
highlighted; double-click to open the component (flows and scripts open on their source). Bodies
are read once per tab, a chunk of rows per request, and read again only for components modified
since - so a second search is instant. **Find usages** on a table's column (Table components tab)
and on an environment variable (Value tab) runs the same search for that name.

## Solution documentation

**Document solutions** (*Solution tools*, with a solution selected) writes a readable inventory as
Markdown, for a handover, an audit, support scoping or a wiki. It opens as a screen, like the
rest. The selected solution is ticked; tick others from the list (filter it by name) to document several together, and **Include
the patches** to bring each ticked solution's patches with it. A component in more than one of
them is documented once, and tables carry a column saying which solutions hold each row.

**Components**:

- the solutions' names, versions, publishers and managed state, and a count of components by type
  (with several solutions, a column per solution and a distinct total);
- **tables** - custom columns with type and requirement, relationships and alternate keys;
- **cloud flows** - on or off, trigger, connectors used, action count and a Mermaid diagram;
- **environment variables** - type, default and the value in this environment, secrets redacted;
- **plug-in steps** - message, table, stage, mode, rank and filtering attributes;
- **security roles** - their privileges on the solutions' tables;
- **dependencies** on components outside the solutions - what one needs and another holds is not
  counted as missing.

**Inventory - for support scoping**, each a page, with its headline numbers in a **Scope summary** on
the index:

- **processes** - classic workflows, business rules, actions, business process flows and cloud flows
  by category (active / total), business rules per table, and each definition with what starts it;
- **plug-ins and custom APIs** - assemblies, plug-in and custom workflow activity classes (every class
  in an assembly the solutions hold), steps per table (sync / async, enabled), and custom APIs;
- **integrations** - service endpoints and webhooks (addresses without their query string) with the
  steps posting to them, connection references, connectors the cloud flows use, custom connectors,
  and the count of environment variables;
- **data volumes** - custom tables with their record counts and custom columns, and out-of-box tables
  the solutions hold or add columns to. Counts are Dataverse's stored snapshot, about a day behind;
  storage in GB is in the Power Platform admin center, not here;
- **execution volumes** - classic workflow runs and cloud flow runs per process over the last 30 days.

**Add environment-wide facts** adds what belongs to the environment rather than any solution:
application users (Microsoft's own service identities left out) and their roles, SharePoint sites,
email server profiles and mailboxes by delivery method, records across every table, note and email
attachment volumes, and system jobs by type over the last 30 days.

Aggregates over more than Dataverse's 50,000-row limit are split by date and added up; cloud flow
runs are counted row by row where the flowrun table will not aggregate.

Choose the sections, and either one Markdown file or a folder with an index and one file per
component - for a docs repository. A section that cannot be read is listed under *Not documented*.

## Entity relationship diagram

**Entity relationship diagram** (*Solution tools*, or the command palette) draws the tables of one or
more solutions with the relationships between them. The selected solution is ticked; tick others
(filter the list by name) to draw several together, and **Include the patches** to bring each ticked
solution's patches with them. **Draw** reads each table's columns, lookups and many-to-many
relationships from the environment's metadata; tables already read are not read again.

- **Your relationships only.** By default the diagram draws what the solutions' publishers made:
  lookup columns and many-to-many relationships named with their prefixes (`ect_`). The platform's
  own - owner, created by, regarding, an account's parent, a contact's merged-into, and those
  Microsoft's apps add (`msdyn_`, `msa_`, `adx_`), which Dataverse also calls custom - come back
  with **The platform's own relationships**. The default solution's publisher counts only when it
  is drawn alone.
- **One line per pair of tables.** Several lookups from one table to another - a visit report with
  thirty lookups to its scored responses - are one line; its hover lists the columns, and each is
  still listed in the box and in the Mermaid.
- **Tables** - the list of tables read lets you leave some out. It starts with the **suggested**
  tables ticked: the solutions' own, the out-of-box tables they add columns to, and the tables
  their own lookups point at. An out-of-box table a solution holds only for a form or a view
  (Audit, Appointment) starts unticked, as does the table behind a many-to-many relationship,
  which is drawn as a line. **Suggested** ticks them again; right-click a table to draw only it and
  the tables related to it.
- **Layout** - *Grouped* (the default) draws related tables near each other in a block about as
  tall as it is wide; a diagram of 15 tables or fewer is laid out in layers either way. *Layered*
  puts tables looked up above the tables that look them up, which grows as wide as its widest
  layer. Lines are routed around the boxes; a table that looks itself up has a loop at its corner.
- **Lines** use crow's-foot ends: a lookup's table is *exactly one* when the lookup is required and
  *zero or one* when it is not, and the table holding it *zero or many*. A many-to-many is dashed,
  with *zero or many* at both ends.
- **Columns** - names only; keys and the lookups drawn (the default: primary key, primary name and
  the lookups with a line); keys and every lookup, those to tables left out too; keys, lookups and
  custom columns; or every column. **PK** and **FK** mark keys, a lookup names the table it points
  at, and required columns are in bold. Mermaid lists every lookup whichever is chosen.
- **Left out, but listed.** These are not drawn unless asked for, but a lookup to one is still
  listed in its table's box, naming it:
  - **reference tables** - types, codes and statuses that other tables look up and that look up
    nothing themselves, which would otherwise stand in a long row across the diagram;
  - **users, teams and business units**, which nearly every table looks up.

  **Tables with no relationships** - ticked tables with no line to another, such as a business
  process flow's table or an activity a solution holds for a form - are left out too, unless no
  table has a line, when they are all there is to draw.
- **Tables outside the solutions** that their lookups point at are drawn dashed, by name only.

The diagram redraws as you change what it shows. **Ctrl+wheel** or the zoom buttons zoom; **Fit**
shows it whole. Double-click a table to open its details.

**Save** writes it as:

- **SVG** - vector, sharp at any size, for Word, PowerPoint, Visio, draw.io or a browser. Hovering a
  line in a browser names its lookup columns;
- **PNG** - a picture at twice the size on screen (smaller for a very large diagram), for slides,
  chats and tickets;
- **Mermaid** - an `erDiagram`, in a `.mmd` file or fenced in a `.md` file, for GitHub, Azure DevOps
  and other wikis. Tables are named by logical name, lines are labelled with their lookup column, and
  columns are listed with their type and keys.

**Export ▾ › Copy** puts the Mermaid or the picture on the clipboard instead. Saved diagrams are drawn
light, whatever the app's theme, and headed with the solutions, the environment, the number of
tables and the day.

## Recent changes

**Recent changes** (sidebar) answers "something broke yesterday - what changed?". It lists every
component in the environment modified in the last 24 hours, 7 days or 30 days, newest first, with
**who modified it** for flows and workflows, web resources, forms, views, plug-in steps and
environment variables. Solution imports, upgrades and uninstalls from Solution history sit on the
same timeline, with their result and any error. Filter by type, or to *unmanaged only* - the direct
customisations that usually cause drift. Double-click a component to open it; export to CSV or
Markdown for an incident write-up.

**Audit history** on a flow, classic workflow, plug-in step or environment variable - in its details
window, the grid's right-click menu, the command palette, or a row's right-click menu here - shows
what the timeline cannot: each audited change to it - when, by whom, and each column's old and new value -
so a flow turned off, a step disabled or a variable's value replaced can be traced. A variable's
history covers its definition and its current value row. It reads Dataverse auditing, so it shows
only what was recorded while auditing was on; the window says whether it is on now for the
environment and the table, and needs the View Audit History privilege. Click an old or new value
to copy it - the whole value, even one too long to show and listed by its size. **Export** writes the
changes as CSV or Markdown, one line per column changed. Any table row's history is in
[Table data](#table-data), or from a link to it with [Audit a row](#audit-a-row).

## Audit a row

A quick audit check of one row - who changed it, when, and each column's old and new value -
without finding it in Table data first. **Audit a row…** (sidebar, under Investigate, or the
command palette) asks for the row in one of two ways:

- **A link to it**, in a field of its own - the browser's address on the row's form
  (`…/main.aspx?…&etn=account&id=…`), an older one that names the table by number (`etc=1`), or a
  Web API one (`…/api/data/v9.2/accounts(…)`). A link is all it needs: while there is one, the
  table and id fields are set aside.
- **Its table and id**, in two fields: the table chosen from the environment's tables (type to
  jump to one by logical name), and the row's id. The table chosen last is filled in next time,
  so checking another row of the same table needs only its id.

It opens with the link and id empty, so a row checked before is not offered again. Under the
fields, **Reads from** shows the tab the history is read in as that tab's environment line -
colour, name and type - this one for a table and id, the tab connected to a link's environment
for a link. A link that names no row is said in red, and the dialog stays open. A link to an
environment no tab is connected to is said as it is typed, in a blue notice, and the main button
becomes **Connect and show history**, which opens a new tab on that environment and shows the
history there.

Or skip the question: paste the link, or type the table and id, into the **command palette**
(`Ctrl+K`) and press Enter. A link is read in the tab connected to its environment, whichever tab
is on show; a link to an environment no tab is connected to says so.

The history opens at once and finds the table and the row as it loads - the same window, columns
named and values formatted as in [Table data](#table-data), with the same export. A row since
deleted still shows its history, and says it is not there now. A table name that is not in the
environment says so where the history would be.

## Table data

**Table data** (sidebar, under Investigate, or *Table data* in the command palette) is a quick,
read-only look at the rows of one table - reference and configuration data, lookup tables,
environment-specific settings, option lists. A table's details window opens it on that table with
**Browse rows**, beside the row count.

- **Choose a table** from the list on the left, searching by display name or logical name.
- **Columns** - the primary name, then the columns of the table's default public view, in the
  view's order (a table with no view shows its primary name and status). **Columns** opens a
  searchable picker of every readable column; **Show columns** reads the rows again with the ones
  ticked, and **Default columns** goes back to the view's. The columns a table was last read with
  are remembered (in `settings.json`, by table, for every environment) and shown the next time it
  is opened; a column the table no longer has is dropped.
- **Labels, not ids** - lookups show the name of the row they point at, choices their label, and
  money and dates Dataverse's own formatting. **View ▾ › Raw values** shows the ids and option
  numbers instead. A ✓ beside **Columns** says the columns shown are the ones remembered for the table.
- **Quick filter** narrows the rows already read to those with the text in any column shown,
  without reading again.
- **Server filters** - **+ Add filter** opens a small form: a column, a comparison and a value
  (*Where Rate greater than 10*); adding it reads the rows again from Dataverse. Add as many as you
  like: a row has to match every one. Each shows as a chip - its ✕ removes it, and **Clear
  filters** removes them all. The comparisons follow the column's type as its metadata states it: text (contains, equals,
  begins with), numbers, choices (by label or number), yes/no, dates (on, on or before, on or after,
  in your time zone), and lookups. A lookup compares the **name of the row it points at** (*Where
  Parent contains Contoso*), through the lookup's relationship to that table's primary name column;
  type a row id (GUID) with equals or does not equal to compare ids instead. A customer or owner
  lookup matches the name in any of the tables it can point at. A column that holds dates as text -
  as some virtual tables do - filters as text. **View ▾ › Active rows only** reads only active rows.
- **Row limit** - 500, 5,000 (the default) or 50,000 rows, sorted by primary name. When the limit
  stops a read before the table runs out, a banner says so; add a server filter or raise the limit.
  **Stop** ends a read in progress.
- **Export** the rows and columns shown, after both filters, as CSV or as a Markdown table with the
  environment and filters above it.
- **The row** - click a row and a pane beside the grid shows its values, with **Open in Power
  Apps ↗** and **Audit history** as buttons, its lookups as links and its related rows listed.
- **Open** - press Enter or double-click a row (or right-click it, **Open in Power Apps ↗**) to open
  it on its form, in the environment's browser profile if one is set. It opens in your default app; where
  there is none, Dataverse asks which app.
- **Follow a lookup** - a lookup's name is a link: click it (or right-click, **Open link**) to open
  the row it points at here, filtered to that row by its id, with the table you came from in a
  trail above the grid - click it to go back, filters and all. **Open link in a new screen**, on the
  right-click menu, opens it in a Table data screen of its own instead. A customer or owner lookup
  opens the table that row is actually in. From there its own lookups and related rows can be
  followed in turn.
- **Related rows** - the column picker lists, after the table's own columns, each table whose rows
  point at this one (*Contact (parentcustomerid)*), one per relationship. Tick one and each row shows
  a **View rows** link that opens that table filtered to the rows whose lookup holds this row - a
  filter chip that can be removed like any other. Only relationships to the table's id, and to
  tables whose rows can be read, are offered. Related rows are links, not values: they are not read
  with the rows, and are left out of the quick filter, copying and export.
- **Audit history** - right-click a row for **Audit history**: each audited change to it - when, by
  whom, the action, and each column's old and new value. Columns are named by their display names,
  and the values are read as the app shows them (RetrieveAuditDetails) - a lookup's name, a
  choice's label, a date in your format - for the newest 250 changes; older ones, and any whose
  details cannot be read, show the stored values. **Export** writes the history as CSV or Markdown,
  one line per column changed with the values whole. It shows only what was recorded while
  auditing was on, says whether it is on now, and needs the View Audit History privilege.
- **Copy** - right-click a cell for **Copy value** (as shown), **Copy raw value** (a lookup's row
  id, a choice's number), **Copy column** (that column's value in every row shown, one per line)
  and **Copy row id**. Select cells and press `Ctrl+C` (or **Copy selected cells**) to copy them
  with their headers, ready to paste into a spreadsheet.

It only ever reads: every request is a GET, and there is nothing in the window that writes, so the
production guard has nothing to guard.

## Overview tab for apps, agents and more

Components without a tab of their own now open on an **Overview**: their key properties, and the
parts they are made of.

| Type | Overview |
| --- | --- |
| Canvas app | Owner, type, version, last published and commit message; the connectors and connection references it uses; who it is shared with, and their role |
| Model-driven app | Version, published date, status, navigation, default and featured, icon and welcome page; checks from Dataverse's app checker and the tab's own; its sitemap, with why each item shows (below); each table with the forms, views and charts chosen for it - or All where none is - and whether the sitemap opens it; dashboards, business process flows and custom pages; its security roles and how many sitemap items each shows; its modern commands, app settings and app-wide scripts |
| Copilot Studio agent | Language, authentication, access, last published; its topics, knowledge sources and actions; the channels set up in its configuration, and the flows its topics and actions call |
| Custom API | Function or action, binding and bound table, plug-in type, run privilege; request parameters and response properties |
| Security role | Its privilege matrix by table, and its other privileges |
| Global choice | Its options with value, label, colour and description; the columns that use it, by table |
| Business process flow | Its stages, with category and table |
| Business rule | Table, scope and state; the rule as If / Else if / Else steps, each with its actions - lock or unlock, show or hide, require, set a value, show an error or a recommendation - instead of raw XAML |

A part that cannot be read is named at the top of the tab rather than left empty.

A canvas app's sharing is not in Dataverse: it is read from the Power Apps API, which shows it only
to the app's owners and co-owners and to environment admins - the tab says so for anyone else.
A model-driven app's sitemap is titled as the app titles it - an item with no title of its own takes
its table's plural name - and names the dashboards it opens. Under each item it says why the item
shows or not:

- the privileges the item's sitemap entry asks for, besides Read on its table;
- which of the roles the app is shared with would not show it on their own, and what they lack -
  a person's roles add up, so this is a guide;
- an item that opens a table the app does not include, or that no role of the app shows, also as
  a check;
- the classic settings the entry carries (Client, SKUs, AvailableOffline...).

A model-driven app's **Checks** come first: the app checker's issues and the tab's own, with the
number of errors and warnings beside the heading, a pill on each, and where it is. An issue about
components the app does not include says how many, and folds the full list under it with **Copy
list**, to find them with a solution's *Add existing*. **Copy table** copies them all. An app with
none says *No problems found*.

**See it as a user…** picks a user and dims what they would not see, from every role they hold
directly and through their teams, with groups and areas left empty dimmed too.

Buttons that open the browser end in ↗. **Play app ↗** opens a canvas app in the player rather than the studio, or a model-driven app in the
environment, and **Show in Environment
admin** opens a security role in the [Environment admin](#environment-admin) role view, with its
users, teams and business units.

## Dependency graph

**Explore graph** on a component's Dependencies tab opens its dependencies as a tree in both
directions - *what depends on this* and *what this needs* - read a level at a time as each node is
expanded. Each node shows its type, whether it is managed, and whether it is **outside the
solution** being viewed, since those are the dependencies that surprise people at import. A
component outside the solution is named from the environment - a column with its table, "Case Party
Count (ect_caseparty)" - and keeps its type and short id only where it cannot be found. The details
window's Dependencies tab names them the same way, and opens them on double-click too.

**What breaks if I remove this?** (Removal impact tab) follows the dependents transitively, up to
four levels or 300 components, and lists everything that would be affected - what lies outside the
solution first. Double-click any component in the solution to open its details. **Copy as
Mermaid** copies the removal impact, or the tree as expanded, as a Mermaid flowchart whose arrows
read "depends on".

## Readiness check

**Readiness check** (`Ctrl+Shift+R`, in the sidebar) asks whether a solution will import cleanly
into another environment and work once it is there. Pick the environment it comes from, the
solution, and the environment it is going to. Both are only read. It reports:

- **Version** - the target already has a newer version (refused), the same one, or has the
  solution unmanaged.
- **Missing dependencies** - components the solution needs without containing them
  (`RetrieveMissingDependencies` in the source) that the target does not have either.
- **Environment variables** - no value in the target and no default to fall back on, or a target
  value identical to the source's (a dev URL that followed the solution to production).
- **Connection references** - new to the target, bound to nothing there, or bound to a connection
  in error.
- **Flows** - off in the source, or owned in the target by a disabled user.
- **Plug-in assemblies** - older in the target (updated by the import) or newer (taken back).
- **Unmanaged layers** on the solution's components in the target, which would hide the import's
  changes (up to 400 components).

Above the findings is the verdict - *Not ready* with its blocker and warning counts, or *Ready
to import* - with a toggle for each severity. Each finding is a *Blocker*, *Warning* or *Note*;
double-click one, or press Enter, to open the component's details. Toggles that hide findings
are said in a notice ("1 note hidden"), and the count reads *9 of 12 findings*. An area that could
not be checked is listed as such rather than passing silently.
**Export ▾** copies the findings as a table or saves the report as Markdown for a pull request or
change ticket.

## Table settings

**Table settings** (`Ctrl+Shift+A`, in the sidebar under *Across environments*) lays out, table by
table, where each environment sends its data beyond Dataverse: **audit**, **change tracking**,
**Synapse Link** (Fabric links included - they are link profiles too) and **Dataverse search**. It
reads every environment ticked across the top - one is enough, several is the point - and writes
nothing.

**Which tables.** *In solutions* takes the tables of the solutions you tick, as one environment
(**From**) holds them; that one list is then checked in every environment, so a table missing
from one shows as missing rather than quietly dropping out. *Every custom table* and *Every table*
need no solution. The choice is remembered.

Each view has a column per environment, in sidebar order, and a **Difference** column naming the
exception - "Off in Prod; missing from UAT". **Findings only** keeps just the rows that differ or
need a look; the filter box narrows every view; **Export ▾** copies or saves the view on screen.

- **Tables** - **Show** picks the setting: *Audit*, *Change tracking*, *Synapse Link*,
  *Dataverse search*, or *All settings* packed into one cell (`A C L S`, a dot where one is off).
  Grey italics mean a setting that holds but does nothing here (a table audited while the
  environment's auditing is off); amber means something is wrong - a table linked without change
  tracking, or switched on for search but not in the index.
- **Columns** - with **Column-level audit** ticked, audit on each column of every table audited in
  at least one environment: custom, writable columns only, managed ones included.
- **Audit gaps** - columns not audited on a table that is: changes going unrecorded. Grouped by
  table, a row per column and a cell per environment (*Not audited*, *Audited*, or a dash).
- **Synapse Link** - every table in every link profile, grouped by environment and profile (its
  folder, state, table count and problems): each table's sync state, Dataverse and lake row
  counts, how many rows the lake is **Behind**, last sync, and what is wrong with it, problems
  first. Tables in a folder that is not counted show in faint italics.
  **Link folders counted** decides which links count as "linked" in the Tables view - untick a
  Fabric link's folder (often `cds_workspace`) to compare the Synapse link alone. Remembered too.
- **Search index** - each environment's Dataverse search index against the tables switched on for
  search: sync state, last sync and the columns indexed (from the table's Quick Find view).
- **Environment** - auditing on or off, access and read logging, audit retention, Dataverse search
  and its index (tables, documents, size), and link profiles.

Anything that could not be read - Synapse Link profiles need read access to them, for one - is
listed above the views, so its silence is not taken for a pass.

## Connection references and deployment settings

- **Connections tab.** A cloud flow's details list the connection references its definition uses;
  a connection reference's details show itself. Each row gives the connector, the bound
  connection, its owner and its status from Power Automate - *Connected*, *Error* with the reason,
  *No connection*, or bound to a connection not shared with you. A flow with a broken reference
  says so, since that is the usual reason a deployed flow will not turn on. *Used by* (the
  Dependencies tab) lists the flows and apps that use a reference.
- **Unbound references in the grid.** Connection references get a sub type of *Has connection* or
  *No connection*, so choosing the Connection Reference type and then *No connection* lists the
  ones still to bind.
- **Deployment settings** (toolbar) writes the file `pac solution import --settings-file` takes
  for the selected solution: each environment variable's schema name and value, and each
  connection reference's logical name, connection id and connector. It can be filled from this
  environment's current values - open the target environment's tab to take its values - or
  written as a blank template. Once saved, the dialog shows where the file went and lists the
  names still blank, with **Open folder** and **Copy path**.

## Quick actions

The most common fixes after a deployment, without leaving for the maker portal:

- **Turn on / Turn off** a cloud flow, **Activate / Deactivate** a classic workflow, business rule
  or action, and **Enable / Disable** a plug-in step - from the details window, or from the grid's
  right-click menu for every selected row at once. In the menu they sit together at the bottom,
  under *Change in {environment}*.
- **Turn on every flow listed that is off…** (right-click menu, when the list has cloud flows)
  checks every cloud flow in the loaded list and turns on the ones that are off.
- **Set value… / Remove current value…** on an environment variable's *Value* tab. The value is
  checked against the variable's type first: a number, yes/no, valid JSON, a non-empty data
  source. Secrets (Key Vault references) are left to the maker portal.

Each goes through the [production guard](#the-production-guard) and is confirmed in a prompt that
names the environment and its type. Each is recorded in the run log under
`%LOCALAPPDATA%\PPObjectSearch\writes\` with the state it replaced and the write that reverses it.

## Application Insights

If an environment's telemetry goes to Azure Application Insights - the Power Platform admin
center's **Data export > App Insights** for Dataverse - the app can read it beside what Dataverse
holds. Nothing is written to Azure.

1. Right-click the environment in the sidebar (or open the account menu at the top right) and
   choose **App Insights resource…**. Every Application Insights resource your account can see in
   Azure is listed, by subscription and resource group. Picking one checks the last day of its
   telemetry and says whether this environment's rows are arriving there.
2. **Only this environment's telemetry** keeps this environment's rows, since one resource can
   receive several environments' export. The export names the environment only in a request's
   URL, so a request is kept when it was made to this environment's host, and a plug-in run or
   exception when it belongs to the same operation as one of those requests. Plug-ins that run
   outside a request - asynchronous ones, for instance - are only seen with the box unticked, which
   is right for a resource that receives this environment alone; the check after picking says
   when every request it found was this environment's.
3. **Failures** then has an **App Insights** source: failed plug-in executions with the exception
   each threw, failed Web API requests, and exceptions neither of those claims. A plug-in failure
   both the trace log and App Insights hold is listed under each but counted once. Opening a
   request or exception takes you to its operation in the resource's Logs in the Azure portal.
4. A plug-in assembly, type or step's details get an **App Insights** tab: executions, failures,
   average and 95th-percentile duration over a period, its latest failures and the selected
   exception in full. It is read only when the tab is shown.

The choice is saved per environment under `AppInsights` in `settings.json`. Reading needs
**Reader** (or **Monitoring Reader**) on the resource, or its resource group or subscription, for
the account the environment's tab is signed in with. Resources in Azure Government and Azure China
are read through those clouds' own endpoints; a GCC environment is taken to use commercial Azure.

**Check Azure access…**, on the same menus, opens the picker and tries each Azure API the feature
uses - Resource Manager to list resources, and the Application Insights query API - as the tab's
account, listing each one there as OK or failed and, for what failed, whether the sign-in client or
the account's Azure role is the reason. **Check Azure access** in the picker runs it again. The
results can be copied, and are written to the log.

## AI assistant

**Ask AI**, at the end of the main window's tab strip and in the title bar of every screen window
(or `Ctrl+Shift+I`), opens a panel beside the screen for asking about what it shows: what a flow does, why its runs
fail, what stands out in a list of users or a solution's import log. Each question is sent with
the screen as it is at that moment, read as text - headings, labels and values as laid out, and
each table's visible columns and the rows its filters let through (the first 300), with selected
rows marked. Flow designs and entity relationship diagrams are sent as their Mermaid. Before you
type, the panel says which screen and environment a question would read; **What's sent** there
shows exactly that text. Each screen keeps its own conversation, moving with it between a tab and a
window; **New chat** starts it over, and **Retry** asks an answer's question again. What the
assistant looked at on the way - another screen, a search - stays beside its answer.

Choose where questions go in **Ask AI settings…**, in the settings menu at the foot of the sidebar
(or from the panel). Its switch turns Ask AI off without forgetting the provider.

| Provider | What it needs | Reads other screens |
| --- | --- | --- |
| **Your Claude subscription, through Claude Code** | [Claude Code](https://code.claude.com) installed and signed in (run `claude` in a terminal once). The app runs the unmodified `claude` program for each question, with all of its tools and MCP servers off, in a folder of its own; it never handles your Claude sign-in. Usage counts against your plan. | No |
| **Claude API key** | A key from [platform.claude.com](https://platform.claude.com), billed to that account. Defaults to `claude-opus-5-5`; server-side fallback is on, so a request the model declines for policy reasons is retried on Anthropic's default fallback model. | Yes |
| **OpenRouter** | An [OpenRouter](https://openrouter.ai) key and any model it lists (**Load models**). | With models that use tools |
| **Ollama** | An [Ollama](https://ollama.com) server - `http://localhost:11434` unless you say otherwise - and one of its models (**Load models**). The app asks for a 32,768-token context, as Ollama's default is too short for most screens; change it in the dialog. | With models that use tools |

API keys are saved in `%LOCALAPPDATA%\PPObjectSearch\ai-keys.dat`, encrypted with DPAPI for your
Windows account - never in `settings.json`. **Test connection** asks the chosen model one short
question with what is on the dialog, saved or not.

With a provider that can use tools, the assistant can also, when a question needs it, list the
app's open screens and environments, read any of them as it reads the one it was asked about, and
search an environment's loaded solution objects. Everything it can do is reading; it cannot change
anything, and neither can the app on its behalf.

### Which environments Ask AI may read

**Production environments start with Ask AI off**, and so does any environment whose type could
not be read - as the write guard does, an unknown type is not taken to be safe. Every other
environment starts allowed. While an environment is off, a question about any screen showing it -
its own view, an object's details from it, a comparison or search that includes it - is refused
before anything is sent, and the assistant's tools neither read nor search it. The panel says so as
soon as such a screen is in front, with **Allow for …**, which asks first.

**Ask AI settings…** lists every environment with a switch, open ones first. Right-click an
environment in the sidebar for **Let AI read this environment**, the same switch. A choice is saved
by host, so it holds in every tab and after a restart; only a choice that differs from the
environment's default is recorded.

## Updates

Once a day the app asks GitHub whether a newer release exists, and if so shows a link to it under
the version in the sidebar. It never downloads or installs anything. Set `"CheckForUpdates": false`
in `settings.json` to turn the check off.

## Logs

Problems the app recovers from, and any unexpected error, are written to
`%LOCALAPPDATA%\PPObjectSearch\logs` - one file a day, kept for two weeks. **Open log folder** is
in the menu behind the sun icon at the bottom of the sidebar; attach the day's file to a problem
report. An unexpected error is also shown, with an offer to copy its details.

## Authentication

By default the app uses Microsoft's pre-consented public client for Dataverse tooling
(`51f81489-12ee-4a9e-aaae-a2591f45987d`, the one PAC CLI and XrmToolBox use), so **no app
registration is needed**. If your tenant blocks it, register your own public client with the
`http://localhost` redirect URI and the Dynamics CRM `user_impersonation` delegated permission,
then set `ClientId` in settings (below).

[Application Insights](#application-insights) is read through Azure Resource Manager and the
Application Insights query API, as the same client. If **Check Azure access…** says the client is
not allowed those APIs in your tenant, give your own registration the **Azure Service Management**
`user_impersonation` and **Application Insights API** `Data.Read` delegated permissions as well.

### Government and China clouds

Environments in the US government and China clouds work like any other. The cloud is told by the
environment's host - `crm9.dynamics.com` (GCC), `crm.microsoftdynamics.us` (GCC High),
`crm.appsplatform.us` (DoD), `crm.dynamics.cn` (China) - and sign-in, Graph, Power Automate, the
Power Platform API (which the production guard asks for the environment type), global discovery
and the maker portal links all go to that cloud's own endpoints. An environment on a custom domain
takes its cloud from the sign-in authority Dataverse names when challenged, accepted only if it is
one of the known clouds' authorities. For `ppos` with a service principal in one of these clouds,
also set `PPOS_CLOUD_ENVIRONMENT` to an environment URL in it.

## Settings

`%LOCALAPPDATA%\PPObjectSearch\settings.json` — written automatically, all fields optional.
Comments and trailing commas are allowed. The file is saved through a temporary file, with the
previous version kept as `settings.json.bak`. If it cannot be read, the app says so at startup,
copies it to `settings.json.bad-<time>`, runs on defaults and does not save over it until it is
fixed and the app restarted.

```jsonc
{
  // Restored tabs, maintained by the app.
  "Tabs": [
    {
      "EnvironmentUrl": "https://contoso.crm11.dynamics.com",
      "TenantId": "00000000-0000-0000-0000-000000000000",
      "AccountId": "<msal home account id>",
      "SolutionUniqueName": "Default"
    }
  ],

  // Use your own app registration instead of the built-in public client.
  "ClientId": null,

  // Solution to select on connect when a tab has no remembered one.
  "DefaultSolutionUniqueName": "Default",

  // "System" follows the Windows app theme; "Light" or "Dark" fixes it. Set from the sidebar.
  "Theme": "System",

  // Whether the main window's object detail pane is showing.
  "IsDetailPaneOpen": true,

  // Where screens such as details and Failures open: "Tab" in the main window, or "Window" each
  // in a window of its own. Set from the sidebar's settings menu.
  "OpenScreensIn": "Tab",

  // Ask AI, set in "Ask AI settings…". Provider is None, ClaudeCode, Anthropic, OpenRouter or
  // Ollama; models left out use the defaults. API keys are not here (see AI assistant).
  "Ai": {
    "Enabled": true,
    "Provider": "Anthropic",
    "AnthropicModel": "claude-opus-5-5",
    "OpenRouterModel": "anthropic/claude-opus-5.5",
    "ClaudeCodeModel": "opus",
    "OllamaUrl": "http://localhost:11434",
    "OllamaModel": "qwen3:14b",
    "OllamaContextLength": 32768,
    "IsPanelOpen": false,
    // Choices that differ from an environment's default: hosts turned off by hand, and
    // production (or unknown-type) hosts allowed by hand. Production starts off.
    "ExcludedEnvironments": [ "contoso-uat.crm11.dynamics.com" ],
    "AllowedEnvironments": [ "contoso.crm11.dynamics.com" ]
  },

  // The Application Insights resource each environment's telemetry is read from, keyed by host.
  // Set with "App Insights resource…" on the environment's menu. Kind is what the resource holds;
  // only "DataverseExport" is read so far.
  "AppInsights": {
    "contoso.crm11.dynamics.com": [
      {
        "Kind": "DataverseExport",
        "ResourceId": "/subscriptions/<id>/resourceGroups/rg-telemetry/providers/microsoft.insights/components/contoso-dataverse",
        "AppId": "00000000-0000-0000-0000-000000000000",
        "Name": "contoso-dataverse",
        "SubscriptionName": "Contoso Production",
        "OnlyThisEnvironment": true
      }
    ]
  },

  // Power Platform environment ids for maker portal links, keyed by host. Only needed if
  // automatic discovery is blocked in your tenant.
  "EnvironmentIds": {
    "contoso.crm11.dynamics.com": "00000000-0000-0000-0000-000000000000"
  },

  // Override the maker portal URL per component type (by type number or component logical name).
  // Placeholders: {envId} {envUrl} {solutionId} {objectId} {entitySet} {name} {logicalName}
  //               {primaryEntity} {primaryEntityId} {workflowIdUnique} {componentType}
  "MakerLinkTemplates": {
    "1": "https://make.powerapps.com/environments/{envId}/entities/{objectId}",

    // Cloud flows are addressed by workflowid under a "cloudflows" segment. If a tenant wants
    // the solution-independent id instead, swap {objectId} for {workflowIdUnique}:
    "29": "https://make.powerapps.com/environments/{envId}/solutions/{solutionId}/objects/cloudflows/{objectId}/view"
  },

  // Environments this app may write reference data to despite being production - or despite their
  // type being unreadable, which is guarded the same way. Sandbox, developer and trial
  // environments need no entry. Matched on host; no wildcards. Set from the sidebar or by hand.
  "AllowProductionWrites": [
    "https://contoso.crm11.dynamics.com"
  ],

  // Saved reference data comparisons, maintained by the Compare data window. Editable by hand -
  // this is the shape a configuration takes.
  "ReferenceDataConfigurations": [
    {
      "Name": "Core reference data",
      "MatchLookupsByName": true,
      "MaxRowsPerEntity": 5000,
      "Entities": [
        {
          "LogicalName": "contoso_category",
          "DisplayName": "Category",

          // "PrimaryId", "AlternateKey" or "Columns".
          "KeySource": "AlternateKey",
          "AlternateKeyName": "contoso_categorycodekey",

          // The key's columns, kept so the comparison still works if the key is later dropped.
          // Also the key itself when KeySource is "Columns".
          "KeyColumns": ["contoso_code"],

          // OData $filter applied to both environments. Omit for every row.
          "Filter": "statecode eq 0",

          // Columns left out of the value comparison. Omit the property entirely (not an empty
          // list) to take the defaults: the primary id and the created/modified/owner columns.
          "ExcludedColumns": ["contoso_categoryid", "createdon", "modifiedon"],

          // The columns chosen for comparison, recorded on save. A column the table gains later is
          // in neither list, so it is reported as new and left out until it is chosen in Settings.
          "ComparedColumns": ["contoso_code", "contoso_name", "contoso_sortorder"],

          "IsEnabled": true
        }
      ]
    }
  ]
}
```

The token cache lives next to it in `msal.cache`, encrypted with DPAPI for the current Windows
user. **Sign out all** deletes it and forgets every account.

## Maker portal links

The solution explorer addresses an object as
`/solutions/{solutionId}/objects/{entitySetName}/{objectId}/view`, where the segment is the
component type's OData entity set name — `roleeditorlayout` becomes `/objects/roleeditorlayouts`.
That segment is read from table metadata rather than guessed, so it is correct for component
types this app has never heard of. Tables and columns use the table designer instead, and cloud
flows are the known exception to the rule: they are `workflow` rows but the portal files them
under `cloudflows`. Copilot Studio agents open in Copilot Studio, business process flows in the
process designer, and business rules in the classic process editor, which hands them to the rule
designer.

Links degrade in steps rather than collapsing to nothing. A component whose object route cannot
be built still links to **that type's object list inside the solution**; only a component whose
type cannot be resolved at all falls back to the solution page. Nothing renders a link that is
known to be dead.

Maker portal routes are not a documented, versioned contract, so anything wrong for your tenant
can be corrected via `MakerLinkTemplates` without a rebuild.

Links need the Power Platform environment id, which is resolved from the organization metadata
and, failing that, from the Global Discovery Service. If neither is reachable the status bar says
so and the names render as plain text; set the id under `EnvironmentIds` to restore linking.

## License

PPObjectSearch is released under the [MIT License](LICENSE). Copyright (c) 2026 Tom Norton.

The released exes also contain third-party code under its own licenses, all MIT:
[AvalonEdit](https://github.com/icsharpcode/AvalonEdit),
[Microsoft Authentication Library for .NET](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet)
and the [.NET runtime](https://github.com/dotnet/runtime).
