# 0001 · .NET, Avalonia and one modular program

**Status:** accepted, 2026-12-22

**Decision.** C# on .NET 10 LTS, Avalonia for the desktop, System.CommandLine for the command line and SQLite for local data. One process, split into projects that depend in one direction: Core, then FileSystem, Storage, Application, and the two interfaces.

**Why.** One engine serves three systems and both interfaces, so they cannot disagree about a plan. Core has no file access, which lets the planner and rules be tested with made-up disks of any size. All dependencies are free and open source.

**Costs.** Portable packages carry the .NET runtime, about 47 MB compressed on Linux. Native file calls are written by hand per system.

**Considered.** Rust would give smaller programs but split the skills needed to contribute. Electron would add a browser. A background service was rejected because nothing here needs one.

**Note.** Avalonia's TreeDataGrid is avoided until its licence terms are confirmed for this project. The folder view uses the MIT-licensed DataGrid.
