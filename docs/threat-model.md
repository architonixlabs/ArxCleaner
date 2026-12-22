# Threat model

## What is worth protecting

1. The person's files.
2. What their file names reveal.
3. Their trust in the numbers.

## Who or what could cause harm

| Threat | Defence in this version | Test |
|---|---|---|
| A bug deletes or changes files | No component can. Compiled assemblies are inspected for file-changing calls and native functions outside a read-only list | `Scanner_and_planner_cannot_change_files`, `Native_calls_are_limited_to_reading`, `Scanning_changes_nothing` |
| A link, mount or swapped folder leads the scan elsewhere | Folders are opened without following links and their identity is checked against the listing | `Links_to_folders_are_not_followed`, `Replaced_folders_and_files_are_detected` |
| Valuable data in a folder that looks disposable | Proof of ownership is required, and protected contents protect the whole folder | `Protected_contents_protect_the_whole_folder` |
| Space is promised that will not appear | Shared, sparse, unknown and unsupported data count as zero | `Hard_links_inside_count_once_and_links_outside_count_zero`, `Invariants_hold_on_random_inputs` |
| A scan downloads online-only files | They are recognised by attributes and never opened | `Links_mounts_and_cloud_folders_are_never_opened` |
| A shared report reveals someone | The report is built from a fixed list of totals | `Shared_report_leaks_no_names_paths_or_identifiers` |
| A file name attacks the terminal | Control characters are shown, not sent | `Terminal_control_codes_in_names_are_shown_not_run` |
| A malicious rule | Rules are strict data with no commands. Only bundled rules load | `Malformed_or_overreaching_rules_are_rejected` |
| Another account reads the history | The data folder is owner-only | `Data_is_readable_only_by_its_owner` |
| A compromised dependency or build | Locked hashes, vulnerability audit, pinned CI actions, minimal permissions, build attestations | CI |

## Not defended

- Another program running as the same person, or an administrator. Either can read the history or replace the program.
- Changes made after a scan. A plan describes the moment of the scan, which is one reason this version cannot act on it.
- Forensic recovery of cleared history. Freed database pages are overwritten, but SSDs keep old copies.
- A tampered download that is not checked. Builds are not signed yet, so compare the hash or attestation.
- Totals in a redacted report. Exact sizes could be recognised by someone who already knows the computer.

## Before anything can be changed

Milestone B adds the dangerous half: stale plans, swaps between check and use, crashes partway, full disks, and restoring over newer files. Its [entry gate](ROADMAP.md) must be met, and this document revised, before that code touches real data.
