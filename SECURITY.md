# Security policy

## Report a problem

Use **Security → Report a vulnerability** on the GitHub repository. Please do not open a public issue, and do not include your own file names. A `demo` or small made-up folder that shows the problem is ideal.

Preview builds are maintained on a best-effort basis. Only the newest one gets fixes.

## Especially important

- Any way for ArxCleaner to change, move or delete a file outside its own data folder or demonstration folder.
- A protected, pinned, recent, shared or unknown item appearing in a plan.
- A scan leaving the chosen folder through a link, junction, mount or swapped folder.
- File contents read without `--duplicates`, or an online-only file being downloaded.
- A name, path or identifier in a shared report, on standard error or in a log.
- Any network connection or started program.

The [threat model](docs/threat-model.md) covers what is and is not defended.
