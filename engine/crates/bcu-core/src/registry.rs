// Port of UninstallTools/Factory/RegistryFactory.cs: reads the Uninstall keys of HKLM/HKCU (64-bit and WOW6432Node).

use crate::cmdline::{extract_guid, split_command};
use crate::entry::{MachineType, UninstallerEntry, UninstallerKind};
use crate::kind::detect_from_uninstall_string;
use rayon::prelude::*;
use std::collections::HashSet;
use std::path::Path;
use winreg::enums::*;
use winreg::{RegKey, RegValue, HKEY};

const UNINSTALL_DIRECT: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
const UNINSTALL_WOW: &str = r"SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
const URL_SOURCES: [&str; 3] = ["URLInfoAbout", "URLUpdateInfo", "HelpLink"];

fn hive_name(h: HKEY) -> &'static str {
    if h == HKEY_LOCAL_MACHINE {
        "HKEY_LOCAL_MACHINE"
    } else {
        "HKEY_CURRENT_USER"
    }
}

fn open(hive: HKEY, path: &str) -> Option<RegKey> {
    RegKey::predef(hive)
        .open_subkey_with_flags(path, KEY_READ | KEY_WOW64_64KEY)
        .ok()
}

fn utf16(bytes: &[u8]) -> String {
    let w: Vec<u16> = bytes.chunks_exact(2).map(|c| u16::from_le_bytes([c[0], c[1]])).collect();
    String::from_utf16_lossy(&w).trim_end_matches('\0').to_string()
}

/// Like BCU's GetStringSafe: any value type rendered as text. Empty strings become None.
pub fn value_to_string(v: &RegValue) -> Option<String> {
    let s = match v.vtype {
        REG_SZ | REG_EXPAND_SZ => utf16(&v.bytes),
        REG_MULTI_SZ => utf16(&v.bytes).replace('\0', " "),
        REG_DWORD if v.bytes.len() >= 4 => u32::from_le_bytes(v.bytes[..4].try_into().ok()?).to_string(),
        REG_QWORD if v.bytes.len() >= 8 => u64::from_le_bytes(v.bytes[..8].try_into().ok()?).to_string(),
        _ => return None,
    };
    let s = s.trim().to_string();
    (!s.is_empty()).then_some(s)
}

fn get_str(key: &RegKey, name: &str) -> Option<String> {
    key.get_raw_value(name).ok().as_ref().and_then(value_to_string)
}

fn get_i64(key: &RegKey, name: &str) -> i64 {
    get_str(key, name).and_then(|s| s.parse::<i64>().ok()).unwrap_or(0)
}

fn value_names(key: &RegKey) -> Vec<String> {
    key.enum_values().filter_map(|r| r.ok().map(|(n, _)| n)).collect()
}

/// UninstallString, or a hidden variant like UninstallString_hidden
fn get_fuzzy(key: &RegKey, names: &[String], name: &str) -> Option<String> {
    get_str(key, name).or_else(|| {
        let lname = name.to_ascii_lowercase();
        names
            .iter()
            .filter(|n| n.to_ascii_lowercase().starts_with(&lname))
            .find_map(|n| get_str(key, n))
    })
}

fn days_in_month(y: i32, m: u32) -> u32 {
    match m {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        2 if (y % 4 == 0 && y % 100 != 0) || y % 400 == 0 => 29,
        2 => 28,
        _ => 0,
    }
}

/// YYYYMMDD only (MSI InstallDate property)
pub(crate) fn parse_install_date_strict(s: &str) -> Option<String> {
    let d = parse_install_date(s)?;
    (d.replace('-', "") == s).then_some(d)
}

/// YYYYMMDD, falling back to YYYYDDMM like the original
pub(crate) fn parse_install_date(s: &str) -> Option<String> {
    if s.len() != 8 || !s.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    let y: i32 = s[0..4].parse().ok()?;
    let a: u32 = s[4..6].parse().ok()?;
    let b: u32 = s[6..8].parse().ok()?;
    let valid = |m: u32, d: u32| y >= 1 && (1..=12).contains(&m) && d >= 1 && d <= days_in_month(y, m);
    if valid(a, b) {
        Some(format!("{y:04}-{a:02}-{b:02}"))
    } else if valid(b, a) {
        Some(format!("{y:04}-{b:02}-{a:02}"))
    } else {
        None
    }
}

fn is_update(key: &RegKey) -> bool {
    if get_str(key, "ParentKeyName").is_some() {
        return true;
    }
    if let Some(rt) = get_str(key, "ReleaseType") {
        let l = rt.to_ascii_lowercase();
        if l.contains("update") || l.contains("hotfix") {
            return true;
        }
    }
    match get_str(key, "") {
        Some(d) => {
            let b = d.as_bytes();
            d.len() > 6 && d.starts_with("KB") && b[2].is_ascii_digit() && b[b.len() - 1].is_ascii_digit()
        }
        None => false,
    }
}

/// MSI packed GUID (registry form) to normal GUID form.
fn unpack_msi_guid(p: &str) -> Option<String> {
    if p.len() != 32 || !p.bytes().all(|b| b.is_ascii_hexdigit()) {
        return None;
    }
    let rev = |s: &str| s.chars().rev().collect::<String>();
    let swap = |s: &str| {
        s.as_bytes()
            .chunks(2)
            .map(|c| format!("{}{}", c[1] as char, c[0] as char))
            .collect::<String>()
    };
    Some(
        format!(
            "{}-{}-{}-{}-{}",
            rev(&p[0..8]),
            rev(&p[8..12]),
            rev(&p[12..16]),
            swap(&p[16..20]),
            swap(&p[20..32])
        )
        .to_ascii_lowercase(),
    )
}

/// GUIDs of installed Windows Installer products (replaces BCU's MsiEnumProducts call).
pub fn msi_products() -> HashSet<String> {
    let mut set = HashSet::new();
    for (hive, path) in [
        (HKEY_LOCAL_MACHINE, r"SOFTWARE\Classes\Installer\Products"),
        (HKEY_CURRENT_USER, r"Software\Microsoft\Installer\Products"),
    ] {
        if let Some(k) = open(hive, path) {
            set.extend(k.enum_keys().filter_map(|r| r.ok()).filter_map(|n| unpack_msi_guid(&n)));
        }
    }
    set
}

fn read_entry(hive: HKEY, parent: &str, name: &str, is64: bool, msi: &HashSet<String>) -> Option<UninstallerEntry> {
    let key = open(hive, &format!(r"{parent}\{name}"))?;
    let names = value_names(&key);

    let uninstall = get_fuzzy(&key, &names, "UninstallString").or_else(|| get_fuzzy(&key, &names, "QuietUninstallString"));
    let quiet = get_fuzzy(&key, &names, "QuietUninstallString");
    let raw_name = get_str(&key, "DisplayName");
    let publisher = get_str(&key, "Publisher");

    let mut e = UninstallerEntry {
        registry_path: Some(format!(r"{}\{parent}\{name}", hive_name(hive))),
        registry_key_name: Some(name.to_string()),
        comment: get_str(&key, "Comment"),
        display_version: get_str(&key, "DisplayVersion").map(|v| {
            v.replace(", ", ".").replace(". ", ".").replace(',', ".").trim().to_string()
        }),
        parent_key_name: get_str(&key, "ParentKeyName"),
        publisher,
        uninstall_string: uninstall,
        quiet_uninstall_string: quiet,
        modify_path: get_str(&key, "ModifyPath"),
        install_location: get_str(&key, "InstallLocation"),
        install_source: get_str(&key, "InstallSource"),
        system_component: get_i64(&key, "SystemComponent") != 0,
        display_icon: get_str(&key, "DisplayIcon"),
        is_registered: true,
        ..Default::default()
    };

    match raw_name {
        Some(n) => e.display_name = n,
        None if e.publisher.is_none() && !e.uninstall_possible() && !e.quiet_uninstall_possible() => return None,
        None => {}
    }

    e.is_protected = get_i64(&key, "NoRemove") != 0;
    e.install_date = get_str(&key, "InstallDate").as_deref().and_then(parse_install_date);
    e.estimated_size_kb = get_i64(&key, "EstimatedSize").max(0) as u64;
    e.about_url = URL_SOURCES.iter().find_map(|n| get_str(&key, n).filter(|s| s.contains('.')));
    e.is_64_bit = if is64 { MachineType::X64 } else { MachineType::X86 };
    e.is_update = is_update(&key);
    e.bundle_provider_key = get_str(&key, "BundleProviderKey")
        .and_then(|s| extract_guid(&s))
        .or_else(|| extract_guid(name))
        .or_else(|| e.uninstall_string.as_deref().and_then(extract_guid));

    e.uninstaller_kind = if get_i64(&key, "WindowsInstaller") != 0 {
        UninstallerKind::Msiexec
    } else if names.iter().any(|n| n.contains("Inno Setup:")) {
        UninstallerKind::InnoSetup
    } else if name.starts_with("Steam App ") {
        UninstallerKind::Steam
    } else {
        e.uninstall_string.as_deref().map(detect_from_uninstall_string).unwrap_or_default()
    };

    // Naked MS keys: product code as key name, only a display name
    if e.uninstaller_kind != UninstallerKind::Msiexec
        && !e.uninstall_possible()
        && !e.quiet_uninstall_possible()
        && e.bundle_provider_key.as_ref().is_some_and(|g| msi.contains(g))
    {
        e.uninstaller_kind = UninstallerKind::Msiexec;
    }

    let full = e.uninstall_string.as_deref().and_then(split_command).map(|(f, _)| f);
    e.uninstaller_location = full
        .as_deref()
        .and_then(|f| Path::new(f).parent())
        .map(|p| p.to_string_lossy().into_owned())
        .filter(|s| !s.is_empty());
    e.is_valid = check_is_valid(full.as_deref(), &e, msi);
    Some(e)
}

/// Port of FactoryTools.CheckIsValid
fn check_is_valid(full: Option<&str>, e: &UninstallerEntry, msi: &HashSet<String>) -> bool {
    let Some(f) = full.filter(|f| !f.is_empty()) else {
        return false;
    };
    let p = Path::new(f);
    let rooted = p.has_root();
    if rooted && p.is_file() {
        return true;
    }
    if e.uninstaller_kind == UninstallerKind::Msiexec {
        return e.bundle_provider_key.as_ref().is_some_and(|g| msi.contains(g));
    }
    !rooted
}

/// All uninstallers registered in the registry, raw (no InfoAdders).
pub fn registry_entries() -> Vec<UninstallerEntry> {
    registry_entries_with(&msi_products())
}

pub fn registry_entries_with(msi: &HashSet<String>) -> Vec<UninstallerEntry> {
    let parents = [
        (HKEY_LOCAL_MACHINE, UNINSTALL_DIRECT, true),
        (HKEY_CURRENT_USER, UNINSTALL_DIRECT, true),
        (HKEY_LOCAL_MACHINE, UNINSTALL_WOW, false),
        (HKEY_CURRENT_USER, UNINSTALL_WOW, false),
    ];
    let jobs: Vec<(HKEY, &str, String, bool)> = parents
        .iter()
        .filter_map(|&(h, p, is64)| open(h, p).map(|k| (h, p, k, is64)))
        .flat_map(|(h, p, k, is64)| {
            k.enum_keys()
                .filter_map(|r| r.ok())
                .map(move |name| (h, p, name, is64))
                .collect::<Vec<_>>()
        })
        .collect();
    // HKEY is a raw pointer; pass the predefined hive as usize across threads
    let jobs: Vec<(usize, &str, String, bool)> = jobs.into_iter().map(|(h, p, n, b)| (h as usize, p, n, b)).collect();
    jobs.par_iter()
        .filter_map(|(h, p, n, b)| read_entry(*h as HKEY, p, n, *b, msi))
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn dates() {
        assert_eq!(parse_install_date("20261205").as_deref(), Some("2026-12-05"));
        assert_eq!(parse_install_date("20263112").as_deref(), Some("2026-12-31")); // YYYYDDMM
        assert_eq!(parse_install_date("2026120"), None);
        assert_eq!(parse_install_date("20261340"), None);
    }

    #[test]
    fn packed_guid() {
        // {90160000-008C-0000-1000-0000000FF1CE} packs to 00006109C80000000100000000F01FEC
        assert_eq!(
            unpack_msi_guid("00006109C80000000100000000F01FEC").as_deref(),
            Some("90160000-008c-0000-1000-0000000ff1ce")
        );
    }

    #[test]
    fn reads_live_registry() {
        let list = registry_entries();
        assert!(!list.is_empty());
        assert!(list.iter().all(|e| e.registry_path.is_some()));
    }
}
