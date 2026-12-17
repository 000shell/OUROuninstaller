// Port of the BCU InfoAdders that fill missing data on registry entries, in BCU's priority order:
// RunFirst: InstallLocationGenerator, MsiInfoAdder; Normal: MsiUninstallStringGenerator,
// InnoSetupQuietUninstallStringGenerator; RunLast: InstallDateAdder.
// Not ported: NsisQuietUninstallStringGenerator (needs BCU's UninstallerAutomatizer.exe),
// GenerateSteamHelperStrings (needs SteamHelper.exe), icon/certificate/size adders.

use crate::entry::{UninstallerEntry, UninstallerKind};
use crate::msi::{pack_guid, MsiProduct};
use rayon::prelude::*;
use std::collections::{HashMap, HashSet};
use std::path::Path;

const DIR_BLACKLIST: [&str; 24] = [
    "Microsoft", "Microsoft Games", "Temp", "Programs", "Common", "Common Files", "Clients", "Downloads",
    "Desktop", "Internet Explorer", "Windows", "Windows NT", "Windows Photo Viewer", "Windows Mail",
    "Windows Defender", "Windows Media Player", "Uninstall Information", "Reference Assemblies",
    "InstallShield Installation Information", "Installer", "winsxs", "WindowsApps", "DirectX", "DirectXRedist",
];

fn starts_with_ci(s: &str, prefix: &str) -> bool {
    s.len() >= prefix.len() && s.is_char_boundary(prefix.len()) && s[..prefix.len()].eq_ignore_ascii_case(prefix)
}

fn env(name: &str) -> Option<String> {
    std::env::var(name).ok().filter(|s| !s.is_empty())
}

/// Port of UninstallToolsGlobalConfig.IsSystemDirectory (without the System attribute check on missing dirs)
pub fn is_system_directory(dir: &str) -> bool {
    let p = Path::new(dir);
    if let Ok(md) = std::fs::metadata(p) {
        use std::os::windows::fs::MetadataExt;
        const FILE_ATTRIBUTE_SYSTEM: u32 = 0x4;
        if md.file_attributes() & FILE_ATTRIBUTE_SYSTEM != 0 {
            return true;
        }
    }
    if env("WINDIR").is_some_and(|w| starts_with_ci(dir, &w)) {
        return true;
    }
    if env("USERPROFILE").is_some_and(|u| starts_with_ci(dir, &format!(r"{u}\Downloads"))) {
        return true;
    }
    p.file_name()
        .and_then(|n| n.to_str())
        .is_some_and(|n| DIR_BLACKLIST.iter().any(|b| b.eq_ignore_ascii_case(n)))
}

fn is_in_program_files(dir: &str) -> bool {
    ["ProgramFiles(x86)", "ProgramW6432", "ProgramFiles"]
        .iter()
        .filter_map(|v| env(v))
        .any(|pf| starts_with_ci(dir, &pf))
}

fn parent_dir(f: &str) -> Option<String> {
    Path::new(f).parent().map(|p| p.to_string_lossy().into_owned()).filter(|s| !s.is_empty())
}

/// MsiInfoAdder: best install folder from component file paths.
fn guess_install_location(files: &[String]) -> Option<String> {
    // (dir, count, has_exe) in first-seen order, so ties resolve like LINQ GroupBy + stable sort
    let mut groups: Vec<(String, usize, bool)> = Vec::new();
    let mut index: HashMap<String, usize> = HashMap::new();
    for f in files {
        if Path::new(f).extension().is_none() {
            continue;
        }
        let Some(d) = parent_dir(f) else { continue };
        let i = *index.entry(d.to_ascii_lowercase()).or_insert_with(|| {
            groups.push((d, 0, false));
            groups.len() - 1
        });
        groups[i].1 += 1;
        groups[i].2 |= f.to_ascii_lowercase().ends_with(".exe");
    }
    let candidates: Vec<&(String, usize, bool)> = groups.iter().filter(|g| !is_system_directory(&g.0)).collect();
    // Exe folders first: prefer Program Files, then the shortest path
    let exe_pick = candidates
        .iter()
        .filter(|g| g.2)
        .min_by_key(|g| (!is_in_program_files(&g.0), g.0.len()));
    if let Some(g) = exe_pick {
        return Some(g.0.clone());
    }
    // Otherwise the folder with the most files
    candidates
        .iter()
        .min_by_key(|g| (!is_in_program_files(&g.0), std::cmp::Reverse(g.1), g.0.len()))
        .map(|g| g.0.clone())
}

fn fill(target: &mut Option<String>, props: &HashMap<String, String>, names: &[&str]) {
    if target.as_deref().is_some_and(|s| !s.is_empty()) {
        return;
    }
    // Like FillInMissingInfoMsiHelper: no break, the last non-empty property wins
    for n in names {
        if let Some(v) = props.get(*n).filter(|v| !v.is_empty()) {
            *target = Some(v.clone());
        }
    }
}

fn apply_msi(e: &mut UninstallerEntry, product: &MsiProduct) {
    let p = &product.props;
    if e.display_name.is_empty() {
        if let Some(n) = p.get("DisplayName") {
            e.display_name = n.clone();
        }
    }
    fill(&mut e.display_version, p, &["DisplayVersion"]);
    fill(&mut e.publisher, p, &["Publisher"]);
    fill(&mut e.install_location, p, &["InstallLocation"]);
    fill(&mut e.install_source, p, &["InstallSource"]);
    fill(&mut e.display_icon, p, &["DisplayIcon"]);
    fill(&mut e.about_url, p, &["HelpLink", "URLUpdateInfo", "URLInfoAbout"]);
    if e.install_date.is_none() {
        e.install_date = p.get("InstallDate").and_then(|d| crate::registry::parse_install_date_strict(d));
    }
    if e.install_location.as_deref().is_none_or(|s| s.trim().is_empty()) {
        e.install_location = guess_install_location(&product.files);
    }
}

/// Strips quotes and a trailing backslash (keeps drive roots like "C:\")
fn trim_dir(s: &str) -> String {
    let t = s.trim().trim_matches('"').trim();
    let stripped = t.trim_end_matches('\\');
    if stripped.len() == 2 && stripped.ends_with(':') {
        format!("{stripped}\\")
    } else {
        stripped.to_string()
    }
}

fn local_date(t: std::time::SystemTime) -> String {
    chrono::DateTime::<chrono::Local>::from(t).format("%Y-%m-%d").to_string()
}

/// InstallDateAdder: creation time of the uninstaller, else last write of the install folder
fn install_date_from_files(e: &UninstallerEntry, full: Option<&str>) -> Option<String> {
    if let Some(f) = full.filter(|f| Path::new(f).is_file()) {
        return std::fs::metadata(f).and_then(|m| m.created()).ok().map(local_date);
    }
    let loc = e.install_location.as_deref()?;
    std::fs::metadata(loc)
        .ok()
        .filter(|m| m.is_dir())
        .and_then(|m| m.modified().ok())
        .map(local_date)
}

pub fn enrich(entries: &mut [UninstallerEntry], msi_installed: &HashSet<String>, products: &HashMap<String, MsiProduct>) {
    entries.par_iter_mut().for_each(|e| {
        // BCU stores InstallLocation without surrounding quotes
        if let Some(l) = e.install_location.as_mut() {
            *l = trim_dir(l);
        }
        if e.install_location.as_deref() == Some("") {
            e.install_location = None;
        }
        let full = e.uninstall_string.as_deref().and_then(crate::cmdline::split_command).map(|(f, _)| f);

        // RunFirst
        if matches!(e.uninstaller_kind, UninstallerKind::Nsis | UninstallerKind::InnoSetup) && e.install_location.is_none() {
            e.install_location = e.uninstaller_location.clone();
        }
        if e.uninstaller_kind == UninstallerKind::Msiexec {
            if let Some(g) = e.bundle_provider_key.clone().filter(|g| msi_installed.contains(g)) {
                if let Some(prod) = pack_guid(&g).and_then(|p| products.get(&p)) {
                    apply_msi(e, prod);
                }
            }
        }

        // Normal
        if e.uninstaller_kind == UninstallerKind::Msiexec {
            if let Some(g) = e.bundle_provider_key.clone() {
                if !e.uninstall_possible() {
                    e.uninstall_string = Some(format!("MsiExec.exe /X{{{g}}}"));
                }
                if !e.quiet_uninstall_possible() {
                    e.quiet_uninstall_string = Some(format!("MsiExec.exe /qb /X{{{g}}} REBOOT=ReallySuppress /norestart"));
                }
            }
        }
        if e.uninstaller_kind == UninstallerKind::InnoSetup {
            if let Some(f) = full.as_deref() {
                e.quiet_uninstall_string = Some(format!("\"{f}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART"));
            }
        }

        // RunLast
        // ApplicationUninstallerEntry.DisplayName falls back to the registry key name
        if e.display_name.trim().is_empty() {
            if let Some(k) = e.registry_key_name.clone() {
                e.display_name = k;
            }
        }
        if e.install_date.is_none() {
            e.install_date = install_date_from_files(e, full.as_deref());
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn location_guess_prefers_exe_dir() {
        let files = vec![
            r"C:\Program Files\App\bin\app.exe".to_string(),
            r"C:\Program Files\App\data\a.dat".to_string(),
            r"C:\Program Files\App\data\b.dat".to_string(),
        ];
        assert_eq!(guess_install_location(&files).as_deref(), Some(r"C:\Program Files\App\bin"));
    }

    #[test]
    fn location_guess_most_files_without_exe() {
        let files = vec![
            r"C:\Program Files\dotnet\packs\ref\a.dll".to_string(),
            r"C:\Program Files\dotnet\packs\ref\b.dll".to_string(),
            r"C:\Program Files\dotnet\packs\c.xml".to_string(),
        ];
        assert_eq!(guess_install_location(&files).as_deref(), Some(r"C:\Program Files\dotnet\packs\ref"));
    }

    #[test]
    fn blacklisted_dirs() {
        assert!(is_system_directory(r"C:\Program Files\Common Files"));
        assert!(!is_system_directory(r"C:\Program Files\SomeApp"));
    }
}

#[cfg(test)]
mod trim_tests {
    use super::trim_dir;

    #[test]
    fn trims() {
        assert_eq!(trim_dir(r#""C:\Program Files\Git\""#), r"C:\Program Files\Git");
        assert_eq!(trim_dir(r"C:\"), r"C:\");
        assert_eq!(trim_dir(r"D:\Games\\"), r"D:\Games");
    }
}
