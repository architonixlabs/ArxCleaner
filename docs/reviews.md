# Reviews

**These are simulated.** One author looked at the build from seven points of view on 2026-12-22. No outside person has reviewed or used it yet.

| Point of view | Realistic failure | Evidence | Result |
|---|---|---|---|
| Everyday user | Reads “20 GiB” as already freed | The plan now shows “Actually freed so far: 0 B” beside the potential figure in both interfaces | Test `Twenty_more_is_exactly_twelve_plus_eight`. Real understanding needs the usability study |
| .NET and Angular developer on metered internet | Agrees to remove `node_modules`, then has to download it on mobile data | Every item states whether it must be downloaded again. `--offline` leaves them out, and `obj` counts as possible internet use | Test `Offline_excludes_anything_that_might_download`. A moved NuGet cache is in the backlog |
| Local AI user | An older PyTorch model called `pytorch_model.bin` is not recognised and sits in a build folder | This was found in review and fixed | Test `Protected_contents_protect_the_whole_folder` |
| Technician | Sends a customer's report that reveals names | The report was compared with the fixture's paths, user and computer names | Test `Shared_report_leaks_no_names_paths_or_identifiers`. Exact totals could still be recognised |
| Accessibility tester | A screen reader announces the goal box without a name | A test found this, and it was fixed | Test `Every_control_has_an_accessible_name`. No session with a real screen reader yet |
| Filesystem engineer | An output file changed yesterday looks months old, because NTFS listings update late | A Windows CI failure led to this. The scanner now trusts the file itself | Test `Newer_time_on_the_file_itself_beats_the_folder_listing`. Source files changed through another hard link are in the backlog |
| Open-source maintainer | A damaged data file stays locked, so the user cannot move it away | Found by Windows CI and fixed | Test `Damaged_database_gives_advice_without_paths` |

## Known false sense of safety

A `bin` folder can hold files someone added by hand or committed to Git. Databases, keys, documents and source files are caught, but a plain `.txt` or `.dll` is not. The explanation says so. This must be solved before anything can be removed, and is part of milestone B.
