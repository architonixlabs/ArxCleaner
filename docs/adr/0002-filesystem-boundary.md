# 0002 · How disks are read and when space can be estimated

**Status:** accepted, 2026-12-22

**Decision**

1. The scanner receives an interface that can only list folders and describe files. Reading contents is a separate interface, passed in only when duplicates are requested. Nothing can write.
2. Files and folders are identified by the system's own volume and file numbers. Folders are opened without following links and checked against the identity seen in the listing. Path prefixes are never used as a security check.
3. Links, junctions, mount points and online-only files are recorded and not entered.
4. Space is estimated only where a file's blocks normally belong to it alone: NTFS, ext2/3/4 and tmpfs. Elsewhere the estimate is zero.
5. A file with several names counts only when every name is in the same plan item.

**Why.** The .NET file API does not expose link counts, allocated size or identity on every system, and it can follow links between a check and its use.

**Costs.** Native code for each system, limited to an allowlist enforced by a test. Mac users get no proposals until clone detection exists. Windows needs one extra open per file inside a candidate folder, to read its link count.
