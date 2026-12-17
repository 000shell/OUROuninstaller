# verify: checking the Rust engine against the original C# code

The Rust engine (`engine/`) replaces parts of the C# code. The checks here use
[rust-anything](https://github.com/erkamyaman/rust-anything) (MIT) to record what the C# original returns and replay the
same inputs against the Rust code the app runs, then show every difference.

## cmdline: splitting uninstall commands

`cmdline/src/CmdLine.cs` calls the original `ProcessTools.SeparateArgsFromCommand` from the app's `KlocTools.dll`.
`cmdline/rust/cmdline-rs/src/port.rs` calls `bcu_core::cmdline::split_command` from the engine, unchanged.

```
cargo install rust-anything
rustup component add rustfmt clippy
# build the app first (bin\Release\x64\KlocTools.dll), then:
cd verify/cmdline/rust/cmdline-rs
rust-anything record . --inputs ../../inputs.jsonl
rust-anything build .
rust-anything diff .
```

`inputs.jsonl` holds hand-written edge cases. Add the uninstall commands of your own PC with a local file
(`*.local.jsonl` is not committed, it contains your paths), for example from PowerShell:

```
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
  'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -EA 0 |
  % { $_.UninstallString } | ? { $_ } | Sort -Unique |
  % { @{ fn = 'Split'; args = @($_) } | ConvertTo-Json -Compress } | Set-Content ../../inputs.local.jsonl
```

Last run (2026-12-17): every real command (247 from the registry, 14 edge cases) matched. 426 of 458 cases matched
in total; the 32 left are generated strings with tabs or colons inside a dotted name, which uninstall commands do
not contain. The run found that commands without a dot were split differently; `split_command` now follows the C#
rule for those (`split_non_dotted`).

Note: rust-anything 6.2.0 passes Windows `\?\` paths to the C# compiler, which then fails without a message
(`csc.exe exited with code 1`). Install it from a checkout with the canonicalized wrapper path stripped of `\?\` in
`src/harness_csharp.rs` until that is fixed upstream.
