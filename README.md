# ArxCleaner

Tell ArxCleaner how much disk space you need. It shows the smallest practical set of things you could remove, what each one would cost you, and why everything else was left alone.

**This is a read-only preview.** It looks, plans and explains. It has no ability to delete, move or change your files, so it does not free any space yet.

![A plan that reaches 20 GiB with two items](docs/images/plan-light.png)

## What it does

- Plans around a goal: “free 20 GiB more” or “end with 20 GiB free”.
- Recognises .NET `bin` and `obj`, Angular caches and Angular `node_modules`, using project evidence and not folder names alone.
- Leaves out anything recent, pinned, shared, stored online, personal, unknown or impossible to measure. It never relaxes a protection to reach a goal.
- Explains every exclusion.
- Shows folders, categories, large and old files, empty folders and what it could not examine.
- Finds exact duplicates if you ask. It never picks one to remove.
- Compares two scans, and writes a report that is safe to share.

It has no account, server, tracking, ads or background process, and makes no network connections.

## Try the demonstration

The demonstration uses a made-up computer. It creates a few tiny files in a private temporary folder and removes them.

**PowerShell**

```powershell
./eng/setup.ps1                                                    # .NET SDK into .\.dotnet if you need it, no elevation
./eng/build.ps1
./eng/arxcleaner.ps1 demo --scenario developer --goal 20GiB        # feasible: 12 + 8 GiB
./eng/arxcleaner.ps1 demo --scenario developer --goal 25GiB        # 5 GiB short
dotnet run --project src/ArxCleaner.Desktop -c Release             # desktop app
```

**POSIX shell**

```sh
./eng/setup.sh
./eng/build.sh
./eng/arxcleaner.sh demo --scenario developer --goal 20GiB
./eng/arxcleaner.sh demo --scenario developer --goal 25GiB
. ./eng/env.sh && dotnet run --project src/ArxCleaner.Desktop -c Release
```

If `setup.ps1` installed the SDK, run `. ./eng/env.ps1` before the last PowerShell command.

| Goal on drive C | Result | Why |
|---|---|---|
| 20 GiB more | Feasible | An idle Angular cache (12 GiB) and idle build output (8 GiB) are the only eligible items, and they add up to exactly 20 GiB |
| 25 GiB more | 5 GiB short | Active dependencies, a pinned model, offline packages, shared data and online-only files stay protected |
| Space freed so far | 0 B | Nothing was removed, and moving files to a trash folder on the same drive would not free space either |

## Scan a folder of your own

```sh
./eng/arxcleaner.sh scan --root ~/projects
./eng/arxcleaner.sh plan --scan <id> --free-additional 5GiB --offline
```

You always choose the folder. There is no “scan everything” default. See the [command line guide](docs/cli.md).

## Supported systems

Windows 11 x64, Linux x64 and macOS on Apple silicon. Space estimates need NTFS, ext4 or tmpfs. On APFS, Btrfs, XFS, ZFS and ReFS files can share data invisibly, so ArxCleaner still shows sizes but proposes nothing. See the [capability matrix](docs/capabilities.md).

## Documentation

| For | Read |
|---|---|
| Using it | [Install](docs/INSTALL.md) · [Command line](docs/cli.md) · [Capabilities](docs/capabilities.md) |
| Trusting it | [Threat model](docs/threat-model.md) · [Security policy](SECURITY.md) · [Performance](docs/performance.md) |
| Contributing | [Contributing](CONTRIBUTING.md) · [Writing rules](docs/rules.md) · [Decisions](docs/adr/) · [Reviews](docs/reviews.md) |
| Project direction | [Status](docs/STATUS.md) · [Roadmap](docs/ROADMAP.md) · [Other tools](docs/competitors.md) |

## Licence

[Apache-2.0](LICENSE), provisional until the project owner confirms it. Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
