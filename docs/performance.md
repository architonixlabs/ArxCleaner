# Performance

Measured, not promised. Your disk, antivirus and file mix will change these numbers.

**Machine:** cloud virtual machine, 4 x64 virtual CPUs, Ubuntu 24.04, ext4. **Files:** 512 bytes each, about 3.4 files per folder. **Cold** means the system's file cache was emptied first. One run each, on 2026-12-22.

| Files | Cache | Scan | Peak memory | CPU time | Read from disk | First progress | Plan | Cancel |
|---:|---|---:|---:|---:|---:|---:|---:|---:|
| 100,000 | Cold | 4.1 s | 201 MiB | 5.8 s | 158 MiB | 0.09 s | 0.1 s | under 5 ms |
| 100,000 | Warm | 1.1 s | 200 MiB | 2.4 s | 0 | 0.06 s | 0.1 s | under 5 ms |
| 1,000,000 | Cold | 39.9 s | 199 MiB | 45.3 s | 1,528 MiB | 0.08 s | 0.6 s | under 5 ms |
| 1,000,000 | Warm | 6.4 s | 203 MiB | 13.8 s | 0 | 0.06 s | 0.7 s | under 5 ms |

A 10,000-file scan on this machine took about 0.3 s with a 76 MiB peak. In CI it took 0.5 s and 63 MiB on Windows Server 2025 (NTFS), 0.2 s and 78 MiB on Ubuntu, and 0.2 to 0.3 s on macOS 15 and 26 (APFS, 3 processors). The macOS memory figures, 69 and 73 MiB, are taken at the end of the scan and are not a peak. Memory did not grow between 100,000 and 1,000,000 files, because lists are bounded and folders are written in batches. Saved history took 75 MiB for the million-file scan.

**Not measured:** responsiveness of the desktop window during a large scan, hard drives, network drives, and large scans on Windows or macOS. CI runs the 10,000-file benchmark on all three systems and prints it.

## Repeat it

```sh
./eng/bench.sh 100000
```

This creates and removes files in a temporary folder. Set `BENCH_BEFORE_COLD` to a command that empties your system's file cache if you want a true cold run. The manual **Performance** workflow runs one million files.

## Budgets

No build fails on time yet, because shared CI machines vary too much. Proposed after ten recorded runs: peak memory under 300 MiB at one million files, and cancel under 250 ms.
