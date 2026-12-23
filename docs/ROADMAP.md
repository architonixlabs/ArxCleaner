# Roadmap

A milestone starts when its entry criteria are met and ships when its release gate passes. Order may change. Dates are not promised.

| Milestone | Outcome | Start when | Release gate |
|---|---|---|---|
| **A · Read-only preview** | Scan, plan, explain | — | This release. See [STATUS](STATUS.md) |
| **B · Recovery** | Quarantine, restore, journal and separately confirmed purge on synthetic data, then one low-risk rule | A passes on all three systems. Mutation design and threat model reviewed | Crash tests at every step, stale-plan and path-swap tests, intact restoration, maintainer review before real data |
| **C · Everyday cleanup** | App caches, old temporary files, browser cache by profile, Trash and installer review, startup and app inventory | B released. Each app's documentation checked | Fixtures per app version, protected browser profile tests, support matrix per system |
| **D · Developer and AI** | Shared cache attribution, dependency maps, model inventory, offline profiles | B released | Disposable .NET, Angular, Python, Docker and model workspaces. Uncertain shared data never counts |
| **E · Long-term value** | What grew back, cache limit advice, opt-in scheduled scans, treemap, similar images | C or D released, with baselines after cleaning | Comparable snapshots, no surprise actions, accessibility and false-positive review |
| **F · Multiple PCs** | Portable policies and offline report comparison | Redacted report format stable | Malformed, stale or incompatible files refused. Approval stays on each computer |
| **G · Distribution** | Signed installers, package managers, optional update check | Owner decides on signing costs and name | Clean-machine tests, provenance, documented rollback |

## Smallest next step

Milestone B, first slice: move one file into a vault and restore it, inside a disposable test folder only, with a journal and a simulated crash at every step. Nothing in the app can reach it.

## Backlog

| Item | Found by | Milestone |
|---|---|---|
| Compare `bin` with the build's own file list, so added files and files committed to Git are protected individually | Filesystem and .NET reviews | B |
| Recheck identity, activity and contents immediately before acting | Threat model | B |
| Test with a genuinely full disk | Prompt section 7 | B |
| Recognise a moved NuGet cache (`NUGET_PACKAGES`) | .NET review | D |
| Attribute pnpm and Ollama shared data | Local AI review | D |
| Certificates in test packages protect all of `node_modules`; allow known public ones | .NET review | D |
| Estimates on APFS, Btrfs, XFS and ReFS | Filesystem review | D |
| On Windows, a source file changed through a different hard link can show an old date in its folder listing | CI | B |
| Folder view counts hard links more than once outside recognised items | Filesystem review | D |
| Keep demonstration scans out of the 20-scan history limit | Everyday review | C |
| Read-only scan of a drive from another computer | Technician review | F |
| Screen reader sessions with Narrator, VoiceOver and Orca | Accessibility review | Before A is called stable |
| Usability study with five everyday users and five developers | Prompt | Before A is called stable |
| Translation, starting with Odia and Hindi | Owner's call | C |
| macOS `.app` bundle, Windows installer | Maintainer review | G |

## Never

Registry cleaning, memory flushing, driver installation, debloating scripts, forced service changes, antivirus claims, optimisation scores and invented speed claims.
