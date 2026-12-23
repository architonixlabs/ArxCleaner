# Writing rules

Rules live in [`core.json`](../src/ArxCleaner.Core/BundledRules/core.json). They are data. There is no field for a command, script, regular expression, absolute path or recursive wildcard, and an unknown field makes the whole file invalid. Only bundled rules are loaded in this version.

A rule can suggest. Protections compiled into the program always win.

## Kinds

| `kind` | Matches | Can be eligible |
|---|---|---|
| `projectDirectory` | A fixed path beside a project file | Yes |
| `knownDirectory` | A path ending in `relativePath` | No, because a name proves nothing |
| `fileType` | Files with a listed extension | No |

## Example

```json
{
  "id": "dotnet.obj",
  "version": "1.0.0",
  "title": ".NET intermediate output (obj)",
  "author": "Architonix Labs",
  "source": "https://learn.microsoft.com/…",
  "kind": "projectDirectory",
  "category": "dotNetBuildOutput",
  "disposition": "eligible",
  "risk": "low",
  "recovery": "rebuildable",
  "network": "possible",
  "projectMarkers": ["*.csproj"],
  "relativePath": "obj",
  "requireInside": ["project.assets.json", "Debug", "Release"],
  "reason": "This folder contains .NET intermediate build files.",
  "consequence": "The next build has to restore packages again.",
  "examples": [
    { "description": "Restore output", "files": ["App/App.csproj", "App/obj/project.assets.json"], "candidate": "App/obj", "eligible": true },
    { "description": "3D models", "files": ["assets/obj/chair.obj"], "candidate": "assets/obj", "eligible": false }
  ]
}
```

| Field | Notes |
|---|---|
| `projectMarkers` | At least one must sit in the project folder. A plain name or `*.ext` |
| `relativePath` | Up to four plain folder names |
| `requireInside` | At least one must sit directly inside. This is the proof of who made the folder. `<version>` matches names like `20.3.12` |
| `protectedExtensions` | Extra file types that protect the whole folder. They add to the built-in list |
| `risk` | How bad losing it is. This is separate from how sure the identification is |
| `recovery` | `rebuildable`, `redownloadable` or `irreversible`. Eligible rules cannot be irreversible or high risk |
| `network` | What getting it back needs: `none`, `possible` or `required`. Say `possible` when unsure |

## Before you submit

1. Cite the application's own documentation. Do not copy from another cleaner.
2. Include an example that must match and at least one that must stay protected. Think of someone who used the same folder name for their own work.
3. Run the test script. Every example is built and scanned as a test.
4. Raise the rule's `version` whenever its meaning changes, so scans made under different versions are not compared as equals.
5. In `consequence`, say what the person has to do next, and do not promise times or that a download still exists.

## Not possible yet

Application or operating system constraints, root tokens, per-rule age conditions and signed community rule packs. See the [roadmap](ROADMAP.md).
