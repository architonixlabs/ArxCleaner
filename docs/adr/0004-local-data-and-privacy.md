# 0004 · What is saved and shared

**Status:** accepted, 2026-12-22

**Decision.** History, pins and settings are one SQLite file in an owner-only folder. It contains paths, because explanations need them. By default 20 scans are kept for up to 90 days. Clearing history overwrites the freed pages and keeps pins.

A scan is hidden until it finishes, so cancelling leaves nothing behind. The data folder is skipped by identity when it lies inside a scanned folder. Migrations only go forward, and an older version refuses newer data.

The shared report is built from a fixed list of totals. It is not a scan with fields removed, so a new field cannot leak by accident.

Error messages leave out paths unless `ARXCLEANER_DEBUG=1` is set. There is no log file.

**Costs.** Anyone who can act as the user can read the history. It is not encrypted, because a key stored beside it would protect little.
