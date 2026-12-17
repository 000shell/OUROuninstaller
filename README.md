# OUROuninstaller

OUROuninstaller is a program uninstaller for Windows. It is a fork of
[Bulk Crap Uninstaller (BCU)](https://github.com/Klocman/Bulk-Crap-Uninstaller) by Marcin Szeniak,
with a fixed dark theme, smooth animations and a Rust engine for the fast parts.

All uninstalling, leftover cleaning and detection features come from BCU. The manual is in
[doc/manual.html](doc/manual.html).

![OUROuninstaller main window](doc/screenshot-main.png)

## Download

Get the latest version from the [Releases page](https://github.com/000shell/OUROuninstaller/releases/latest):

- `OUROuninstaller-<version>-setup.exe`: installer. Adds a Start menu shortcut and an entry in
  Windows "Installed apps" to uninstall it.
- `OUROuninstaller-<version>-portable.zip`: extract it anywhere and run `OUROuninstaller.exe`.
  Settings are saved in the same folder.

Both include the .NET runtime, so nothing else has to be installed. Windows 10 (1903) or newer, 64-bit.

The files are not code-signed, so Windows SmartScreen may show "Windows protected your PC" the first
time. Click **More info** and then **Run anyway**. `SHA256SUMS.txt` on the release page lists the
checksums of the files.

**Updates**: at every start OUROuninstaller checks this repository for a newer release and asks
if you want to download it ("Skip this version" hides that version). Turn it off in
Settings > Miscellaneous, or check manually with Help > Check for updates.

## What is different from BCU

- **Dark theme fixes**: readable column headers, light icons on the toolbars and menus, a light
  outline around dark app icons, and a dark loading screen for the app list.
- **Animations**: windows open with a short pop-in and close with a fade, tabs slide when you
  switch them, menus fade in, and changing the color mode crossfades into the new theme.
  The animations are paced by the display compositor, so they follow the monitor's refresh rate.
- **Smooth scrolling**: the mouse wheel scrolls the app list pixel by pixel instead of jumping.
- **Rust engine** (`engine/`): registry, Steam and Windows Store scanning and the leftover
  scanners run in Rust (`bcu_ffi.dll`). If the DLL is missing, the original C# code runs instead.
- **More dark controls**: rounded dark buttons, check boxes and radio buttons, dark tabs, grids and
  borders in every window.
- **English only**: the translations and the language selection were removed.
- **Private**: no usage statistics, crash reports, ratings or user ID. The code that sent them was
  removed. Errors are written to `OUROuninstaller.log` next to the program. The only network
  access is the update check, which reads this repository's releases (see
  [PrivacyPolicy.txt](PrivacyPolicy.txt)).
- New name and gold coin icon.

Set `OURO_NO_ANIM=1` to turn the animations off.

## Building

Requirements: Visual Studio 2022 Build Tools (.NET 9 SDK) and the Rust toolchain (`cargo`).

```
MSBuild source\BulkCrapUninstaller\BulkCrapUninstaller.csproj -restore -p:Configuration=Release -p:Platform=x64
```

The build runs `cargo build --release -p bcu-ffi` in `engine/` and copies the DLL next to
`bin\Release\x64\OUROuninstaller.exe`.

Release files (portable zip and installer) are built by
`powershell -ExecutionPolicy Bypass -File tools\build-release.ps1` into `bin\release-out`.
The installer needs [Inno Setup](https://jrsoftware.org/isinfo.php); pass `-SkipInstaller` without it.

Pushing a tag like `v1.1` runs the [release workflow](.github/workflows/release.yaml): it builds
both files on GitHub, tests the installer and publishes them as a GitHub release. The version
comes from `<Version>` in `source/Directory.Build.props` and must match the tag.

## Credits and license

OUROuninstaller is based on Bulk Crap Uninstaller, Copyright (c) Marcin Szeniak,
<https://github.com/Klocman/Bulk-Crap-Uninstaller>. Both are licensed under the Apache License 2.0
(see [Licence.txt](Licence.txt) and [NOTICE](NOTICE)).

OUROuninstaller is not affiliated with or supported by the BCU project. Do not report
OUROuninstaller issues to BCU.
