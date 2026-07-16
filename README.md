# Cloud Catalog

Civil 3D plugin that syncs **gravity pipe** and **pressure pipe** catalog registry settings when a project-aware drawing is opened from an **Autodesk Forma** project via **Desktop Connector**.

**Publisher:** Samir Rezk

---

## What it does

When a Forma drawing with Connected Support Files is active, the plugin:

1. Confirms the drawing is in a Desktop Connector workspace (`…\ACCDocs\…`)
2. Verifies Connected Support Files are active (`PROJECTAWARE = 1`)
3. Reads `.autodesk.support\.autodesk.support.config.json` for `supportFileFolders`
4. **Gravity (pipe network):** finds `*.apc` catalogs, reads GUIDs from each file, writes paths to `AeccUiNetwork*`
5. **Pressure:** finds `*.sqlite` catalogs, reads `CATALOG_ID` metadata, writes GUID paths to `AeccPressurePipes*` and `UtilitiesContent\ContentPath`
6. Restores original registry values when Forma drawings close, a local drawing is activated, or Civil 3D quits

---

## Commands

| Command | Description |
|---|---|
| `SETCLOUDCATALOG` | Manually sync catalogs for the active drawing |
| `CHECKCLOUDCATALOG` | Show detected catalog paths and GUIDs without writing the registry |

### Command messages

| Situation | Message |
|---|---|
| Drawing not in a Forma project | `The current drawing is not saved in an Autodesk Forma project folder.` |
| Connected Support Files not configured | `Please Set up the Autodesk Forma project with Connected Support Files (Project Aware) settings.` |
| Catalog folder not in support files | `Please add Pipe or Pressure Network Catalog folder to your project Connected Support Files (Project Aware) settings.` |
| Sync applied | `Cloud Catalog set from Autodesk Project: <Project Name>` |
| Registry reverted | `Pipe and Pressure Catalog settings restored.` |
| Pressure GUID repathed | `Pressure Catalog does not have unique SQLite GUID, please select database file in Set Pressure Network Catalog dialog before working in the drawing` |

---

## Requirements

- Civil 3D 2025, 2026, or 2027 (64-bit)
- Autodesk Desktop Connector
- .NET 8 SDK (Civil 3D 2025/2026)
- .NET 10 SDK (optional, for Civil 3D 2027 builds)

---

## Build and install

From the project root:

```powershell
.\build-and-install.ps1
```

Civil 3D 2027 (requires .NET 10 SDK):

```powershell
.\build-and-install.ps1 -IncludeNet10 $true
```

Build only:

```powershell
dotnet build CloudCatalog.sln -c Release -p:Platform=x64
```

Publish output is copied into the bundle automatically:

```
bundle\CloudCatalog.bundle\Contents\net8\    ← Civil 3D 2025 / 2026
bundle\CloudCatalog.bundle\Contents\net10\   ← Civil 3D 2027 (with -p:IncludeNet10=true)
```

### Manual install

```powershell
dotnet publish src\CloudCatalog\CloudCatalog.csproj -c Release -f net8.0-windows -p:Platform=x64 -o bundle\CloudCatalog.bundle\Contents\net8
Copy-Item -Path "bundle\CloudCatalog.bundle" `
          -Destination "$env:APPDATA\Autodesk\ApplicationPlugins\CloudCatalog.bundle" `
          -Recurse -Force
```

### Uninstall

```powershell
Remove-Item -Recurse -Force "$env:APPDATA\Autodesk\ApplicationPlugins\CloudCatalog.bundle"
```

Restart Civil 3D after install or uninstall.

---

## Forma project setup

Add pipe and/or pressure catalog folders to **Connected Support Files** in the Forma project. The plugin reads only folders listed in `supportFileFolders` inside `.autodesk.support\.autodesk.support.config.json`.

Example folders:

- `Project Files/Support/AeccCatalog` — gravity `.apc` catalogs
- `Project Files/Support/PressureCatalog` — pressure `.sqlite` catalogs

---

## Registry keys

| Key | Purpose |
|---|---|
| `HKCU\…\Profiles\<profile>\Preferences\AeccUiNetwork*` | Gravity catalog GUID → `.apc` path |
| `HKCU\…\Profiles\<profile>\Preferences\AeccPressurePipes*` | Pressure catalog GUID → `.sqlite` path |
| `HKCU\Software\Autodesk\UtilitiesContent\1.0\ContentPath` | Pressure catalog folder for Civil 3D UI |

Original values are snapshotted at plugin init and restored when no Forma drawings remain active.

---

## Logs

```
%LOCALAPPDATA%\CloudCatalog\sync.log
```

---

## Source layout

```
CloudCatalog.sln
Directory.Build.props          AutoCAD/Civil 3D path detection, bundle paths
build-and-install.ps1          Publish and install script

src\
  CloudCatalog\                 AutoCAD host — plugin entry, commands, document events
    Host\                       Scheduler, registry revert, service wiring
  CloudCatalog.Core\            Catalog scanning, registry I/O, config parsing
    Abstractions\
    Logging\
    Models\
    Registry\
    Services\

bundle\
  CloudCatalog.bundle\
    PackageContents.xml         ApplicationPlugins manifest
    Contents\                   Published DLLs (build output, not in source control)
      net8\
      net10\
```
