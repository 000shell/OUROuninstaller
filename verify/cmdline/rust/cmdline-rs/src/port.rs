//! The Rust side of the check: OUROuninstaller's engine splitter (`bcu-core/src/cmdline.rs`), called as is.
//! `rust-anything diff` compares it with the C# original recorded by `record`.

#![forbid(unsafe_code)]

/// Port of `Split` (`src/CmdLine.cs:11`): the engine's `split_command`.
pub fn split(command: String) -> Result<Option<Vec<String>>, String> {
    Ok(bcu_core::cmdline::split_command(&command).map(|(file, args)| vec![file, args]))
}
