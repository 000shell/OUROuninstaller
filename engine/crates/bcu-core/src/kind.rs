// Port of UninstallTools/Factory/InfoAdders/UninstallerTypeAdder.GetUninstallerType
// and ApplicationEntryTools.PathPointsToMsiExec.

use crate::cmdline::split_command;
use crate::entry::UninstallerKind;
use std::path::Path;

fn contains_ci(hay: &str, needle: &str) -> bool {
    hay.to_ascii_lowercase().contains(&needle.to_ascii_lowercase())
}

pub fn path_points_to_msiexec(path: &str) -> bool {
    let l = path.to_ascii_lowercase();
    l.contains("msiexec ") || l.contains("msiexec.exe") || l.ends_with(".msi")
}

/// Detects installer technology from an uninstall string. May read the uninstaller file (NSIS check).
pub fn detect_from_uninstall_string(uninstall: &str) -> UninstallerKind {
    let l = uninstall.to_ascii_lowercase();
    if path_points_to_msiexec(uninstall)
        || (l.contains(r"\package cache\{") && l.contains(r"}\") && l.contains(".exe"))
    {
        return UninstallerKind::Msiexec;
    }
    if l.contains("sdbinst") && l.contains(".sdb") {
        return UninstallerKind::SdbInst;
    }
    if contains_ci(uninstall, r"InstallShield Installation Information\{") {
        return UninstallerKind::InstallShield;
    }
    if l.contains("powershell.exe") || l.contains(".ps1") {
        return UninstallerKind::PowerShell;
    }

    let Some((file, _)) = split_command(uninstall) else {
        return UninstallerKind::Unknown;
    };
    let p = Path::new(&file);
    if !p.is_absolute() || !p.is_file() {
        return UninstallerKind::Unknown;
    }
    if is_inno_name(p) && p.with_extension("dat").is_file() {
        return UninstallerKind::InnoSetup;
    }
    // NSIS: the original scans the whole file for "Nullsoft"; same here but on raw bytes
    if let Ok(bytes) = std::fs::read(p) {
        if bytes.windows(8).any(|w| w == b"Nullsoft") {
            return UninstallerKind::Nsis;
        }
    }
    UninstallerKind::Unknown
}

/// Inno Setup uninstallers are named unins000.exe, unins001.exe, ...
fn is_inno_name(p: &Path) -> bool {
    let Some(stem) = p.file_stem().and_then(|s| s.to_str()) else {
        return false;
    };
    let s = stem.to_ascii_lowercase();
    // regex unins\d\d\d (unanchored, like the original)
    s.as_bytes()
        .windows(8)
        .any(|w| &w[..5] == b"unins" && w[5..].iter().all(u8::is_ascii_digit))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn msi_strings() {
        assert_eq!(
            detect_from_uninstall_string("MsiExec.exe /X{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}"),
            UninstallerKind::Msiexec
        );
        assert_eq!(
            detect_from_uninstall_string(r#""C:\ProgramData\Package Cache\{33d1fd90-4274-48a1-9bc1-97e33d9c2d6f}\vcredist_x86.exe" /uninstall"#),
            UninstallerKind::Msiexec
        );
    }

    #[test]
    fn other_strings() {
        assert_eq!(detect_from_uninstall_string(r"sdbinst.exe -u C:\x.sdb"), UninstallerKind::SdbInst);
        assert_eq!(detect_from_uninstall_string("powershell.exe -File x.ps1"), UninstallerKind::PowerShell);
        assert_eq!(detect_from_uninstall_string(r"C:\does\not\exist.exe"), UninstallerKind::Unknown);
    }

    #[test]
    fn inno_name() {
        assert!(is_inno_name(Path::new(r"C:\a\unins000.exe")));
        assert!(!is_inno_name(Path::new(r"C:\a\uninstall.exe")));
    }
}
