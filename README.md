# OUROuninstaller

OUROuninstaller is a program uninstaller for Windows. It is a fork of
[Bulk Crap Uninstaller (BCU)](https://github.com/Klocman/Bulk-Crap-Uninstaller) by Marcin Szeniak,
with a fixed dark theme, smooth animations and a Rust engine for the fast parts.

All uninstalling, leftover cleaning and detection features come from BCU. The manual is in
[doc/manual.html](doc/manual.html).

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
- New name and gold coin icon. Nothing is sent to BCU's servers: no usage statistics, crash reports
  or ratings. The update check reads this repository's releases.

Set `OURO_NO_ANIM=1` to turn the animations off.

## Building

Requirements: Visual Studio 2022 Build Tools (.NET 9 SDK) and the Rust toolchain (`cargo`).

```
MSBuild source\BulkCrapUninstaller\BulkCrapUninstaller.csproj -restore -p:Configuration=Release -p:Platform=x64
```

The build runs `cargo build --release -p bcu-ffi` in `engine/` and copies the DLL next to
`bin\Release\x64\OUROuninstaller.exe`.

## Credits and license

OUROuninstaller is based on Bulk Crap Uninstaller, Copyright (c) Marcin Szeniak,
<https://github.com/Klocman/Bulk-Crap-Uninstaller>. Both are licensed under the Apache License 2.0
(see [Licence.txt](Licence.txt) and [NOTICE](NOTICE)).

OUROuninstaller is not affiliated with or supported by the BCU project. Do not report
OUROuninstaller issues to BCU.
