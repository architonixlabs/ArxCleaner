# Command line

Run `arxcleaner <command> --help` for every option. From source, use `./eng/arxcleaner.sh` or `./eng/arxcleaner.ps1`.

| Command | Purpose |
|---|---|
| `demo [--scenario developer\|all-protected\|empty] [--goal 20GiB \| --reach-free 20GiB]` | Plan on a made-up computer |
| `scan --root <folder> [--root <folder>] [--duplicates]` | Examine folders you name. Without `--duplicates` only names, sizes and dates are read |
| `plan --scan <id> [--volume <id>] --free-additional 20GiB \| --reach-free 20GiB [--offline] [--strategy <name>]` | Simulate a plan |
| `explain --scan <id> --finding <id>` | Why an item is or is not eligible |
| `compare --before <id> --after <id>` | Changes between two scans of the same folders |
| `report --scan <id> [--redact]` | Shareable JSON. Always redacted |
| `pin add\|remove --scan <id> --finding <id>`, `pin list` | Keep an item, and everything in it, out of every plan |
| `history`, `history clear` | List or forget saved scans |

`--volume` can be left out when the scan covers one drive. Strategies are `lowest-disruption` (default), `least-redownload` and `fewest-actions`.

Sizes are binary: 1 GiB is 1,073,741,824 bytes. Machine output always uses exact bytes.

## Output for scripts

`--format json` writes one document to standard output. Progress and problems go to standard error.

```json
{ "schemaVersion": "1.0", "type": "plan", "data": { } }
```

Within schema version 1, fields may be added but not removed or given a new meaning. Local output contains paths. Only `report` is safe to share.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Finished. A plan that falls short is still a success; read `shortfallBytes` |
| 1 | Unexpected or unsupported |
| 2 | The command was not written correctly |
| 3 | No such scan, item or drive |
| 4 | The folder cannot be scanned safely |
| 5 | Saved data could not be read or written |
| 130 | Cancelled. Nothing was saved |

A scan that could not examine everything returns 0, warns on standard error and reports its issues in the output.

## Environment

| Variable | Effect |
|---|---|
| `ARXCLEANER_STATE` | Folder for history, pins and settings |
| `ARXCLEANER_DEBUG=1` | Full error details, which may include file names |
