# Contributing

## Set up

Run `./eng/setup.ps1` or `./eng/setup.sh`, then the matching `build` and `test` scripts. Setup downloads the pinned .NET SDK into `.dotnet` only if you have no suitable one, and checks its SHA-512.

Never point a development build at your own disk to try something out. Use `demo`, or a small folder made for the purpose.

## Layout

| Project | Responsibility |
|---|---|
| `ArxCleaner.Core` | Domain, rules, protections and planner. No file access |
| `ArxCleaner.FileSystem` | Native adapters, scanner, duplicate analysis, virtual disks |
| `ArxCleaner.Storage` | Local SQLite history, pins and settings |
| `ArxCleaner.Application` | The service both interfaces share, and the demonstration |
| `ArxCleaner.Cli`, `ArxCleaner.Desktop` | Thin interfaces |

## Rules that do not bend

- No code that deletes, moves or edits scanned files. This belongs to milestone B, behind its [entry gate](docs/ROADMAP.md).
- No network access, telemetry or started programs.
- An unknown is treated as protected, and unknown space counts as zero.
- A new native call must be read-only and be added to the allowlist in `SafetyTests.cs`, with a reason in the pull request.
- Another language or process needs a decision record first.

## Changes

1. Add a test that fails without your change. For anything touching protection, include a case that must stay protected.
2. Run the test script. Warnings are errors. Do not skip or weaken a test to make it pass.
3. Update the documents your change affects, and `CHANGELOG.md` if users will notice.
4. New dependencies need an open-source licence compatible with Apache-2.0. Commit the updated lock files and `THIRD-PARTY-NOTICES.md`.

Do not copy rules, code, text or artwork from other cleaners. See the [rule guide](docs/rules.md) for sourcing.

Write interface text in plain language: say what happens to the person's files, and admit what is not known.

By contributing you agree that your work is licensed under Apache-2.0.
