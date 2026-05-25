# Project Jumper

Project Jumper is a PowerToys Run plugin for opening project, episode, shot, and latest media files from a production folder.

Use the `pr` keyword:

```text
pr /set
pr demo 010
pr demo 010 img
pr /drive P: project
```

## Folder Model

Project Jumper expects a folder layout like this:

```text
D:\Projects\
  DemoProject\
    001\
      010\
        preview.mp4
        frame.png
```

`ProjectsBasePath` points to the folder containing all projects. `CurrentProject` stores the active project folder name.

## Commands

- `pr` shows current project, history, settings, and virtual drive status.
- `pr /set [filter]` selects the active project from `ProjectsBasePath`.
- `pr /history` shows recent opened targets.
- `pr /clearhistory` clears recent paths and queries.
- `pr <episode>` opens an episode folder.
- `pr <episode> <shot>` opens a shot folder.
- `pr <episode> <shot> img` opens the newest image in that shot folder.
- `pr <episode> <shot> vid` opens the newest video in that shot folder.
- `pr <episode> <shot> wf` opens the newest workfile in that shot folder.

## Virtual Drive Option

Project Jumper can map a drive letter to a project folder with Windows `subst`. This is useful when creative apps or project files need assets to appear under a stable drive letter.

Examples:

```text
pr /drive
pr /drive P: project
pr /drive P: base
pr /drive P: D:\Projects\DemoProject
pr /drive off
```

Targets:

- `project` maps the letter to the active project root.
- `base` maps the letter to `ProjectsBasePath`.
- a folder path maps the letter to that exact folder.

If `UseForOpenedPaths` is `true`, Project Jumper opens matching results through the mapped drive letter whenever possible.

The mapping is session-local Windows `subst` state. It can be removed with `pr /drive off` or with:

```powershell
subst P: /D
```

## Settings

Copy `settings.example.json` into the installed plugin folder as `settings.json`, then edit it.

```json
{
  "ProjectsBasePath": "D:\\Projects",
  "CurrentProject": "DemoProject",
  "VirtualDrive": {
    "Letter": "P:",
    "TargetPath": "{CurrentProjectPath}",
    "UseForOpenedPaths": true,
    "AutoMapOnProjectSelect": false
  },
  "RecentBasePaths": [],
  "RecentQueries": []
}
```

`TargetPath` accepts:

- `{CurrentProjectPath}`
- `{ProjectsBasePath}`
- an absolute folder path

## Build

PowerToys must be installed because the plugin references `Wox.Plugin.dll` from the PowerToys install directory.

```powershell
dotnet build PowerToysRun-ProjectJumper.slnx -c Release
```

## Install Locally

Preview:

```powershell
pwsh -NoProfile -File scripts/install-plugin.ps1
```

Install and reload PowerToys Run:

```powershell
pwsh -NoProfile -File scripts/install-plugin.ps1 -Apply -RestartPowerToysRun
```

## Smoke Test

The smoke test can create a temporary `subst` mapping on a free drive letter, validate path translation, and remove it immediately:

```powershell
dotnet run --project tools/ProjectJumperSmoke -- --map-smoke
```

