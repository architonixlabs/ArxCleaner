# Other tools

What similar tools offer, and what ArxCleaner does about it. This comes from public documentation. **Nothing here was tested hands-on**, and no tool is ranked.

**Evidence:** *Page reachable* means the official page opened on the date shown and the capability is as described in the project's founding research. *Not checked* means the page could not be opened from the build environment, so treat the row as unverified. Editions and systems marked *unknown* need someone to look.

| Product | Edition | System | Observed capability | Evidence | Checked | Our choice | Main risk | Milestone | Test |
|---|---|---|---|---|---|---|---|---|---|
| [Windows Storage Sense](https://learn.microsoft.com/en-us/windows/configuration/storage/storage-sense) | Built in | Windows | Scheduled cleanup and storage policy | Page reachable | 2026-12-22 | Integrate: explain it, avoid double scheduling | Two tools acting on the same files | C | Planned |
| [PC Manager](https://pcmanager.microsoft.com/en-us) | Free | Windows | System tools and cleanup | Page reachable | 2026-12-22 | Integrate: link to it | Overlap | C | Planned |
| [CCleaner Professional](https://support.ccleaner.com/articles/en_US/Master_Article/benefits-of-ccleaner-professional) | Paid | Unknown | Cleaning and updates | Page reachable | 2026-12-22 | Defer app caches. Exclude registry cleaning | Lost trust from bad rules | C | Planned |
| [Performance Optimizer](https://www.ccleaner.com/ccleaner/performance-optimizer) | Paid | Unknown | Controls background apps | Page reachable | 2026-12-22 | Defer a startup list. Exclude forced changes | Disrupting apps | C | Planned |
| [CCleaner Cloud for Business](https://www.ccleaner.com/legal/products-policy) | Business, availability unknown | Unknown | Policies and actions on many computers | Page reachable | 2026-12-22 | Defer: portable policy, no remote actions | Remote damage at scale | F | Planned |
| [CleanMyMac](https://macpaw.com/support/cleanmymac/knowledgebase/smart-care), [Space Lens](https://macpaw.com/support/cleanmymac/knowledgebase/space-lens) | Unknown | macOS | Guided care, visual disk map | Page reachable | 2026-12-22 | Implement plain-language review and folder view. Defer the map | Pictures that cannot be used without sight | A, E | `Folders_items_and_history_can_be_browsed` |
| [Revo Uninstaller](https://www.revouninstaller.com/buy-now-revo-uninstaller-pro/) | Pro | Windows | Uninstall and leftovers | Page reachable | 2026-12-22 | Integrate official uninstallers | Leftovers that belong to another app | C | Planned |
| [BCUninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller) | Open source | Windows | Batch uninstall | Not checked | — | Integrate official uninstallers | As above | C | Planned |
| [BleachBit](https://www.bleachbit.org/features), [CleanerML](https://docs.bleachbit.org/cml/cleanerml/) | Open source | Unknown | Preview, privacy tools, community rules | Page reachable | 2026-12-22 | Implement strict rules with counterexamples. Rules not copied | A bad community rule | A | `Bundled_examples_behave_as_described` |
| [TreeSize](https://manuals.jam-software.com/treesize/EN/snapshots.html) | Unknown | Windows | Compares snapshots | Page reachable | 2026-12-22 | Implement scan comparison. Defer regrowth | Comparing unlike scans | A, E | `Reports_changes_and_flags_what_cannot_be_compared` |
| [diskonaut](https://github.com/imsnif/diskonaut) | Open source | Unknown | Disk navigation in a terminal | Not checked | — | Implement a table view | — | A | `Folders_items_and_history_can_be_browsed` |
| [Czkawka](https://github.com/qarmin/czkawka) | Open source | Unknown | Duplicates and similar media | Not checked | — | Implement exact duplicates, read-only. Defer similar images | Losing an original | A, E | `Finds_only_identical_files_and_never_proposes_them` |
| [npkill](https://github.com/voidcosmos/npkill), [Kondo](https://github.com/tbillington/kondo) | Open source | Unknown | Finds dependencies and build output | Not checked | — | Implement with project evidence and activity checks | A name taken as proof | A | `Protected_contents_protect_the_whole_folder` |
| [Mole](https://github.com/tw93/mole/blob/main/README.md) | Open source | Unknown | Dry runs, recent-activity protection | Not checked | — | Implement “why left out” for every item | Unclear exclusions | A | `Every_other_group_is_left_out_for_the_right_reason` |
| [DevMachineCleaner](https://github.com/Maks417/DevMachineCleaner), [mcdu](https://github.com/mikalv/mcdu) | Open source | Unknown | Developer and AI cache cleanup | Not checked | — | Defer shared-data attribution. Models protected | Counting shared data twice | D | `Shared_data_counts_only_when_every_name_is_selected_together` |
| [DriveKeeper](https://linad3d.github.io/drivekeeper/) | Unknown | Windows | Relocates growing caches | Page reachable | 2026-12-22 | Defer: measure regrowth, suggest the app's own setting. Exclude forced links | Broken updates | E | Planned |

## Features by decision

| Decision | Features | Reason |
|---|---|---|
| Implement | Goal planning, evidence, exclusions, pins, exact duplicates, comparison | The core promise, possible without changing anything |
| Integrate | Storage Sense, official uninstallers, `dotnet nuget`, `hf cache` | The owner of the data knows it best |
| Defer | Quarantine, app and browser caches, similar images, schedules, several computers | Need recovery or more evidence first |
| Exclude | Registry cleaning, memory flushing, drivers, debloating, antivirus claims, scores | Likely harm or no proven benefit |

ArxCleaner's difference is choosing around a goal and explaining the rest. That advantage is a hypothesis until the [usability study](ROADMAP.md) is done.
