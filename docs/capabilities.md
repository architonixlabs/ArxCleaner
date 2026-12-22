# Capability matrix

What this preview does on each kind of storage. “Not tested” means exactly that.

## Systems

| System | Scan | Space estimates | How it was tested |
|---|---|---|---|
| Windows 11 x64 | Yes | NTFS | Automated tests on Windows Server 2025 x64, NTFS. Not tested by hand on Windows 11 |
| Linux x64 | Yes | ext2/3/4, tmpfs | Automated tests on Ubuntu 24.04 x64, ext4 |
| macOS on Apple silicon | Yes | None, because APFS files can share data | See [STATUS](STATUS.md) for the latest automated result |
| Windows on ARM, Linux on ARM, Intel Mac | No | No | Not supported |

## Storage

| Storage | Behaviour |
|---|---|
| Local NTFS, ext4 | Full support |
| ReFS, Dev Drive, APFS, Btrfs, XFS, ZFS | Sizes are shown, nothing is proposed |
| FAT, exFAT | Windows: refused. Elsewhere: sizes only |
| Removable drives | Treated by file system. Unplugging during a scan is reported as incomplete. Not tested on real hardware |
| Network folders | Refused on Windows. Not tested elsewhere |
| Encrypted (BitLocker, LUKS, FileVault) | Works when unlocked, because the file system looks ordinary. Not tested |
| Virtual disks, WSL | Disk images are protected files. Their insides are not examined |
| OneDrive and similar | Online-only files are listed, never opened and count as zero |

## File features

| Feature | Behaviour |
|---|---|
| Links, junctions, mount points | Reported, never followed |
| Hard links | Counted once in an item. Zero if any name is outside the plan |
| Sparse and compressed files | Space used on disk, not apparent size |
| Snapshots and shadow copies | Not detected. A snapshot can keep deleted data, so the real gain can be smaller than the estimate |
| Unreadable folders | Reported. Anything containing one is never proposed |

## Actions

| Action | Available |
|---|---|
| Scan, plan, explain, compare, redacted report | Yes |
| Exact duplicates | Yes, on request. Reads file contents in the chosen folders |
| Delete, trash, quarantine, uninstall, run cleanup tools | No |
| Scheduled scans, notifications, updates | No |
