# Third-party components

ArxCleaner is built with the packages below. All are open source. `./eng/sbom.sh` writes the full machine-readable inventory, and `packages.lock.json` in each project records the exact version and content hash.

| Package | Version | Licence | Project |
|---|---|---|---|
| Avalonia | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | BSD-3-Clause (ANGLE) | https://avaloniaui.net/ |
| Avalonia.BuildServices | 12.0.0 | MIT | https://avaloniaui.net/ |
| Avalonia.Controls.DataGrid | 12.1.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Desktop | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Fonts.Inter | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.FreeDesktop | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.FreeDesktop.AtSpi | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.HarfBuzz | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Native | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Remote.Protocol | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Skia | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Themes.Fluent | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.Win32 | 12.2.2 | MIT | https://avaloniaui.net/ |
| Avalonia.X11 | 12.2.2 | MIT | https://avaloniaui.net/ |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |
| HarfBuzzSharp | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/ |
| HarfBuzzSharp.NativeAssets.Linux | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/ |
| HarfBuzzSharp.NativeAssets.macOS | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/ |
| HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | MIT | https://go.microsoft.com/fwlink/ |
| MicroCom.Runtime | 0.11.7 | MIT |  |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | https://docs.microsoft.com/dotnet/standard/data/sqlite/ |
| Microsoft.Data.Sqlite.Core | 10.0.16 | MIT | https://docs.microsoft.com/dotnet/standard/data/sqlite/ |
| SkiaSharp | 3.119.4 | MIT | https://go.microsoft.com/fwlink/ |
| SkiaSharp.NativeAssets.Linux | 3.119.4 | MIT | https://go.microsoft.com/fwlink/ |
| SkiaSharp.NativeAssets.macOS | 3.119.4 | MIT | https://go.microsoft.com/fwlink/ |
| SkiaSharp.NativeAssets.Win32 | 3.119.4 | MIT | https://go.microsoft.com/fwlink/ |
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.14 | Apache-2.0 |  |
| SQLitePCLRaw.core | 2.1.14 | Apache-2.0 |  |
| SQLitePCLRaw.lib.e_sqlite3 | 2.1.14 | Apache-2.0 |  |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.14 | Apache-2.0 |  |
| System.CommandLine | 2.0.16 | MIT | https://github.com/dotnet/command-line-api |
| Tmds.DBus.Protocol | 0.94.1 | MIT |  |

Also included inside those packages or the self-contained build:

| Component | Licence |
|---|---|
| .NET runtime | MIT |
| Inter typeface | SIL Open Font License 1.1 |
| SQLite | Public domain |
| Skia | BSD-3-Clause |
| HarfBuzz | MIT-style ("Old MIT") |

Used only to build and test, and not shipped: xunit.v3 (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), Avalonia.Headless (MIT), CycloneDX for .NET (Apache-2.0).
