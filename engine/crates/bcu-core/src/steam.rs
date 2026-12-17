// Port of SteamFactory + SteamHelper's library scan: reads Steam's own files instead of running SteamHelper.exe.
// Games already listed in the registry ("Steam App <id>") get missing data filled in; the rest are added.

use crate::entry::{UninstallerEntry, UninstallerKind};
use std::path::{Path, PathBuf};
use winreg::enums::*;
use winreg::RegKey;

/// Quoted tokens of a Valve KeyValues (.vdf/.acf) file, with \\ and \" unescaped
fn tokens(text: &str) -> Vec<String> {
    let mut out = Vec::new();
    let mut chars = text.chars();
    while let Some(c) = chars.next() {
        if c != '"' {
            continue;
        }
        let mut s = String::new();
        while let Some(c) = chars.next() {
            match c {
                '\\' => {
                    if let Some(n) = chars.next() {
                        s.push(n);
                    }
                }
                '"' => break,
                _ => s.push(c),
            }
        }
        out.push(s);
    }
    out
}

/// Values of every `"key" "value"` pair with this key (case-insensitive)
fn values<'a>(toks: &'a [String], key: &str) -> Vec<&'a str> {
    toks.windows(2).filter(|w| w[0].eq_ignore_ascii_case(key)).map(|w| w[1].as_str()).collect()
}

pub fn steam_dir() -> Option<PathBuf> {
    let from_cu = RegKey::predef(HKEY_CURRENT_USER)
        .open_subkey(r"Software\Valve\Steam")
        .and_then(|k| k.get_value::<String, _>("SteamPath"))
        .ok();
    let from_lm = || {
        RegKey::predef(HKEY_LOCAL_MACHINE)
            .open_subkey(r"SOFTWARE\Wow6432Node\Valve\Steam")
            .and_then(|k| k.get_value::<String, _>("InstallPath"))
            .ok()
    };
    from_cu
        .or_else(from_lm)
        .map(|p| PathBuf::from(p.replace('/', "\\")))
        .filter(|p| p.is_dir())
}

fn library_dirs(steam: &Path) -> Vec<PathBuf> {
    let mut libs = vec![steam.to_path_buf()];
    if let Ok(text) = std::fs::read_to_string(steam.join(r"steamapps\libraryfolders.vdf")) {
        for p in values(&tokens(&text), "path") {
            let pb = PathBuf::from(p);
            if !libs.iter().any(|l| l.to_string_lossy().eq_ignore_ascii_case(&pb.to_string_lossy())) {
                libs.push(pb);
            }
        }
    }
    libs.into_iter().filter(|l| l.join("steamapps").is_dir()).collect()
}

fn game_entries(steam: &Path) -> Vec<UninstallerEntry> {
    let steam_exe = steam.join("steam.exe");
    let mut out = Vec::new();
    for lib in library_dirs(steam) {
        let apps = lib.join("steamapps");
        let Ok(rd) = std::fs::read_dir(&apps) else { continue };
        for f in rd.flatten() {
            let name = f.file_name().to_string_lossy().to_lowercase();
            if !(name.starts_with("appmanifest_") && name.ends_with(".acf")) {
                continue;
            }
            let Ok(text) = std::fs::read_to_string(f.path()) else { continue };
            let t = tokens(&text);
            let first = |k: &str| values(&t, k).first().map(|s| s.to_string());
            let (Some(id), Some(title)) = (first("appid"), first("name")) else { continue };
            if id.parse::<u64>().is_err() {
                continue;
            }
            let install = first("installdir").map(|d| apps.join("common").join(d).to_string_lossy().into_owned());
            out.push(UninstallerEntry {
                display_name: title,
                install_location: install,
                uninstall_string: Some(format!("\"{}\" steam://uninstall/{id}", steam_exe.display())),
                uninstaller_kind: UninstallerKind::Steam,
                estimated_size_kb: first("SizeOnDisk").and_then(|s| s.parse::<u64>().ok()).map_or(0, |b| b / 1024),
                publisher: None,
                registry_key_name: Some(format!("Steam App {id}")),
                is_valid: true,
                is_orphaned: true,
                ..Default::default()
            });
        }
    }
    out
}

/// Steam library games plus the Steam client itself, like SteamFactory.GetUninstallerEntries.
pub fn steam_entries() -> Vec<UninstallerEntry> {
    let Some(steam) = steam_dir() else { return vec![] };
    let mut out = game_entries(&steam);
    let uninstaller = steam.join("uninstall.exe");
    out.push(UninstallerEntry {
        display_name: "Steam".into(),
        about_url: Some("http://steampowered.com/".into()),
        install_location: Some(steam.to_string_lossy().into_owned()),
        display_icon: Some(steam.join("Steam.exe").to_string_lossy().into_owned()),
        uninstaller_kind: UninstallerKind::Nsis,
        is_valid: uninstaller.is_file(),
        uninstall_string: Some(uninstaller.to_string_lossy().into_owned()),
        publisher: Some("Valve Corporation".into()),
        registry_key_name: Some("Steam".into()),
        // Same fixed size as BCU, avoids scanning every game
        estimated_size_kb: 1024 * 700,
        ..Default::default()
    });
    out
}

/// Merges Steam library games into `list`.
pub fn merge_steam(list: &mut Vec<UninstallerEntry>) {
    let Some(steam) = steam_dir() else { return };
    for g in game_entries(&steam) {
        let existing = list.iter_mut().find(|e| e.is_registered && e.registry_key_name == g.registry_key_name);
        match existing {
            Some(e) => {
                if e.install_location.is_none() {
                    e.install_location = g.install_location;
                }
                if e.estimated_size_kb == 0 {
                    e.estimated_size_kb = g.estimated_size_kb;
                }
            }
            None => list.push(g),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn vdf_tokens() {
        let text = r#""libraryfolders" { "0" { "path" "C:\\Program Files (x86)\\Steam" "apps" { "730" "123" } } "1" { "path" "D:\\SteamLibrary" } }"#;
        let t = tokens(text);
        assert_eq!(values(&t, "path"), vec![r"C:\Program Files (x86)\Steam", r"D:\SteamLibrary"]);
    }

    #[test]
    fn acf_fields() {
        let text = "\"AppState\"\n{\n\t\"appid\"\t\t\"730\"\n\t\"name\"\t\t\"Counter-Strike 2\"\n\t\"installdir\"\t\t\"Counter-Strike Global Offensive\"\n\t\"SizeOnDisk\"\t\t\"2048\"\n}";
        let t = tokens(text);
        assert_eq!(values(&t, "appid"), vec!["730"]);
        assert_eq!(values(&t, "SizeOnDisk"), vec!["2048"]);
    }
}
