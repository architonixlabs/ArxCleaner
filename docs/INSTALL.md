# Install, update and remove

ArxCleaner is a portable folder. It installs no service, starts nothing at sign-in and never asks for administrator rights.

## Before you run it

Preview builds are **not signed**, so Windows SmartScreen or macOS Gatekeeper will warn you. Check the download first.

```powershell
(Get-FileHash .\arxcleaner-<version>-win-x64.zip -Algorithm SHA256).Hash   # compare with the .sha256 file
```

```sh
sha256sum -c arxcleaner-<version>-linux-x64.tar.gz.sha256        # Linux
shasum -a 256 -c arxcleaner-<version>-osx-arm64.tar.gz.sha256    # macOS
gh attestation verify arxcleaner-<version>-linux-x64.tar.gz --repo architonixlabs/arxcleaner
```

## Run

Unpack the archive anywhere you can write.

| | Desktop app | Command line |
|---|---|---|
| Windows 11 | `ArxCleaner.Desktop.exe` | `arxcleaner.exe` |
| Linux | `./ArxCleaner.Desktop` | `./arxcleaner` |
| macOS (Apple silicon) | `./ArxCleaner.Desktop` | `./arxcleaner` |

The desktop app on Linux needs X11 or XWayland, plus `libfontconfig1`, `libice6` and `libsm6`.

## Your data

Scan history, pins and settings are kept in one private folder:

| System | Folder |
|---|---|
| Windows | `%LOCALAPPDATA%\ArxCleaner` |
| Linux | `$XDG_STATE_HOME/arxcleaner`, or `~/.local/state/arxcleaner` |
| macOS | `~/Library/Application Support/ArxCleaner` |

Set `ARXCLEANER_STATE` to use another folder, for example on another drive when this one is full.

## Update or go back

Unpack the new version beside the old one and run it. Your data is upgraded the first time. An older version refuses to open data written by a newer one, so copy the data folder first if you may want to go back.

## Remove

Delete the unpacked folder and the data folder above. Nothing else is left behind.
