# Status

**Updated:** 2026-12-22 · **Version:** 0.1.0-preview.1 (unreleased) · **Milestone:** A, read-only preview

Milestone A is built and works on Windows and Linux. macOS is not proven yet. This is a tested preview, not a product proven in daily use: nobody outside development has used it, and builds are not signed.

## Test results

Latest results for the code, commit `4309653`, from [CI run 51167362008](https://github.com/architonixlabs/arxcleaner/actions/runs/51167362008).

| System | Engine tests | Desktop tests | Package runs | 10,000-file scan |
|---|---|---|---|---|
| Windows Server 2025 x64, NTFS | 178 passed, 7 skipped | 9 passed | Yes | 0.5 s, 63 MiB |
| Ubuntu 24.04 x64, ext4 | 184 passed, 1 skipped | 9 passed | Yes | 0.2 s, 78 MiB |
| macOS 15 Apple silicon, APFS | **No result.** The job was still waiting for a machine | No result | No result | No result |

Skipped tests need another system. Each names its reason in the log. Windows skips cover Unix permissions, pipes, case-sensitive names and invalid text names. Two of the skips there have no Windows equivalent yet: an unreadable folder, and refusing a data folder that holds other files.

The desktop app is tested without a display, in both themes. The packaged Linux build was also started on a virtual display and opened its first screen. Nobody has used it by hand on any system.

## What works

Everything in the [README](../README.md) and the required 20 GiB, 25 GiB and “reach 20 GiB free” scenarios. The command line and desktop app give the same plan, and a test checks it.

## Known gaps

- Nothing can be removed. This is deliberate.
- No proposals on APFS, Btrfs, XFS, ZFS or ReFS, so Mac users see sizes only.
- `bin` may contain files added by hand or committed to Git. The app warns about this but cannot detect it.
- No session with a real screen reader, a full disk, an unplugged drive or a real OneDrive folder.
- Window responsiveness during large scans has not been measured.
- English only. No installer or macOS app bundle.
- Eight pages in [the comparison](competitors.md) could not be opened and are marked.

More in the [roadmap backlog](ROADMAP.md#backlog).

## Decisions for the owner

1. Confirm Apache-2.0.
2. Confirm the name. `arxcleaner` was unused on nuget.org on 2026-12-22. GitHub, trademarks, domains and app stores were not checked.
3. Turn on private vulnerability reporting in the repository settings. `SECURITY.md` relies on it.
4. Choose a private contact for conduct reports.
5. Decide whether to pay for Windows and Apple signing. Both need a verified identity.

## Next session

1. Get a macOS result and fix what it shows.
2. Try the desktop app by hand on Windows 11.
3. Begin the [smallest next step](ROADMAP.md#smallest-next-step) of milestone B.
