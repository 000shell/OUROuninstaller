// Ports of the junk scanners. Each returns candidate items; nothing is modified.

use crate::confidence::{self as cf, Record};
use crate::paths::{self, env, eq_ci, is_inside, normalize};
use crate::{JunkItem, JunkKind};
use bcu_core::enrich::is_system_directory;
use bcu_core::msi::pack_guid;
use bcu_core::{UninstallerEntry, UninstallerKind};
use rayon::prelude::*;
use std::collections::HashSet;
use std::path::Path;
use winreg::enums::*;
use winreg::RegKey;

const QUESTIONABLE_DIR_NAMES: [&str; 6] = ["install", "settings", "config", "configuration", "users", "data"];
const KEY_BLACKLIST: [&str; 6] = ["Microsoft", "Wow6432Node", "Windows", "Classes", "Clients", "RegisteredApplications"];
const INSTALL_DIR_VALUES: [&str; 9] = [
    "InstallDir", "Install_Dir", "Install Directory", "InstDir", "ApplicationPath", "Install folder",
    "Last Stable Install Path", "TARGETDIR", "JavaHome",
];
const EXE_PATH_VALUES: [&str; 5] = ["exe64", "exe32", "Executable", "PathToExe", "ExePath"];
const EXE_OR_DIR_VALUES: [&str; 5] = ["Path", "Path64", "pth", "PlayerPath", "AppPath"];
const KEY_LM: &str = r"HKEY_LOCAL_MACHINE\SOFTWARE";
const KEY_CU: &str = r"HKEY_CURRENT_USER\SOFTWARE";
const KEY_LM_WOW: &str = r"HKEY_LOCAL_MACHINE\SOFTWARE\Wow6432Node";
const KEY_CU_WOW: &str = r"HKEY_CURRENT_USER\SOFTWARE\Wow6432Node";
const SOFTWARE_KEYS: [&str; 8] = [
    KEY_LM,
    KEY_CU,
    r"HKEY_CURRENT_USER\SOFTWARE\Classes\VirtualStore\MACHINE\SOFTWARE",
    r"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\VirtualStore\MACHINE\SOFTWARE",
    KEY_LM_WOW,
    KEY_CU_WOW,
    r"HKEY_CURRENT_USER\SOFTWARE\Classes\VirtualStore\MACHINE\SOFTWARE\Wow6432Node",
    r"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\VirtualStore\MACHINE\SOFTWARE\Wow6432Node",
];

pub struct Context<'a> {
    pub all: &'a [UninstallerEntry],
    pub prohibited: HashSet<String>,
    program_files: Vec<String>,
    search_dirs: Vec<String>,
    windir: String,
}

impl<'a> Context<'a> {
    pub fn new(all: &'a [UninstallerEntry]) -> Self {
        Context {
            all,
            prohibited: paths::known_folders(),
            program_files: paths::program_files(),
            search_dirs: paths::junk_search_dirs(),
            windir: env("WINDIR").map(|w| normalize(&w).to_lowercase()).unwrap_or_else(|| r"c:\windows".into()),
        }
    }

    fn is_known_folder(&self, p: &str) -> bool {
        self.prohibited.contains(&normalize(p).to_lowercase())
    }

    fn other_locations(&self, target: &UninstallerEntry) -> Vec<&str> {
        self.all
            .iter()
            .filter(|e| !std::ptr::eq(*e, target) && e.registry_path != target.registry_path)
            .filter_map(|e| e.install_location.as_deref())
            .filter(|l| !l.is_empty())
            .collect()
    }
}

/// JunkCreatorBase.CheckIfDirIsStillUsed
fn still_used(location: &str, others: &[&str]) -> bool {
    let loc = location.to_lowercase();
    !loc.is_empty() && others.iter().any(|o| o.trim_end_matches('\\').to_lowercase().starts_with(&loc))
}

/// JunkCreatorBase.GetJunkNodeFromLocation
fn node_from_location(ctx: &Context, others: &[&str], dir: &str, scanner: &'static str) -> Option<JunkItem> {
    let full = normalize(dir);
    let p = Path::new(&full);
    if full.to_lowercase().contains(&ctx.windir) || !p.is_dir() || p.parent().is_none() {
        return None;
    }
    let mut node = JunkItem::new(JunkKind::Directory, full.clone(), scanner);
    node.confidence.add(cf::EXPLICIT_CONNECTION);
    if still_used(&full, others) {
        node.confidence.add(cf::DIRECTORY_STILL_USED);
    }
    Some(node)
}

pub fn install_location(ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let Some(loc) = t.install_location.as_deref().filter(|l| !l.trim().is_empty()) else { return vec![] };
    if ctx.program_files.iter().any(|pf| eq_ci(pf, loc)) {
        return vec![];
    }
    let others = ctx.other_locations(t);
    node_from_location(ctx, &others, loc, "Install location")
        .map(|mut n| {
            if t.uninstaller_kind == UninstallerKind::StoreApp {
                n.confidence.add(cf::IS_STORE_APP);
            }
            n
        })
        .into_iter()
        .collect()
}

pub fn uninstaller_location(ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let Some(loc) = t.uninstaller_location.as_deref().filter(|l| !l.is_empty()) else { return vec![] };
    let others = ctx.other_locations(t);
    let in_pf = ctx.program_files.iter().any(|pf| normalize(loc).to_lowercase().starts_with(&pf.to_lowercase()));
    if in_pf && !still_used(&normalize(loc), &others) {
        return node_from_location(ctx, &[], loc, "Uninstaller location").into_iter().collect();
    }
    if t.uninstaller_kind == UninstallerKind::Msiexec {
        if let (Some(g), Ok(rd)) = (t.bundle_provider_key.as_deref(), std::fs::read_dir(loc)) {
            return rd
                .flatten()
                .filter(|d| d.file_name().to_string_lossy().to_lowercase().contains(g))
                .map(|d| {
                    let kind = if d.path().is_dir() { JunkKind::Directory } else { JunkKind::File };
                    let mut n = JunkItem::new(kind, d.path().to_string_lossy(), "Uninstaller location");
                    n.confidence.add(cf::EXPLICIT_CONNECTION);
                    n
                })
                .collect();
        }
    }
    vec![]
}

fn is_reparse_point(p: &Path) -> bool {
    use std::os::windows::fs::MetadataExt;
    const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;
    std::fs::symlink_metadata(p).is_ok_and(|m| m.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT != 0)
}

fn subdirs(dir: &Path) -> Vec<std::path::PathBuf> {
    std::fs::read_dir(dir)
        .map(|rd| rd.flatten().map(|d| d.path()).filter(|p| p.is_dir() && !is_reparse_point(p)).collect())
        .unwrap_or_default()
}

/// CommonDriveJunkScanner: AppData, ProgramData, Start Menu, Program Files... down to 3 levels
pub fn common_drive(ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let others = ctx.other_locations(t);
    ctx.search_dirs
        .par_iter()
        .flat_map_iter(|d| drive_recursive(ctx, t, &others, Path::new(d), 0))
        .collect()
}

fn drive_recursive(ctx: &Context, t: &UninstallerEntry, others: &[&str], dir: &Path, level: i32) -> Vec<JunkItem> {
    let mut added: Vec<JunkItem> = Vec::new();
    let mut deeper: Vec<JunkItem> = Vec::new();
    let parent = dir.to_string_lossy().into_owned();
    for sub in subdirs(dir) {
        let sub_s = sub.to_string_lossy().into_owned();
        if is_system_directory(&sub_s) {
            continue;
        }
        let mut new_idx = None;
        if !ctx.is_known_folder(&sub_s) {
            let name = sub.file_stem().map(|s| s.to_string_lossy().into_owned()).unwrap_or_default();
            let mut conf: Vec<Record> = cf::generate(&name, &parent, level, t, |p| ctx.is_known_folder(p));
            if !conf.iter().any(|r| r.change > 0) {
                conf.clear();
            } else if QUESTIONABLE_DIR_NAMES.iter().any(|q| q.eq_ignore_ascii_case(&name)) {
                conf.push(cf::QUESTIONABLE_DIRECTORY_NAME);
            }
            if !conf.is_empty() {
                let mut node = JunkItem::new(JunkKind::Directory, sub_s.clone(), "Drive");
                node.confidence.add_range(conf);
                if still_used(&sub_s, others) {
                    node.confidence.add(cf::DIRECTORY_STILL_USED);
                }
                added.push(node);
                new_idx = Some(added.len() - 1);
            }
        }
        if level > 1 {
            continue;
        }
        let nodes = drive_recursive(ctx, t, others, &sub, level + 1);
        if let Some(i) = new_idx {
            let has_files = std::fs::read_dir(&sub).is_ok_and(|rd| rd.flatten().any(|d| d.path().is_file()));
            if !has_files {
                let subs = subdirs(&sub);
                if subs.iter().all(|s| nodes.iter().any(|n| eq_ci(&n.path, &s.to_string_lossy()))) {
                    added[i].confidence.add(cf::ALL_SUBDIRS_MATCHED);
                }
            }
        }
        deeper.extend(nodes);
    }
    let names: Vec<String> = added
        .iter()
        .map(|n| Path::new(&n.path).file_stem().map(|s| s.to_string_lossy().into_owned()).unwrap_or_default())
        .collect();
    for i in cf::similar_name_hits(t, ctx.all, &names) {
        added[i].confidence.add(cf::USED_BY_SIMILAR_NAMED_APP);
    }
    added.extend(deeper);
    added
}

fn split_hive(full: &str) -> Option<(RegKey, &str)> {
    let (hive, rest) = full.split_once('\\').unwrap_or((full, ""));
    let h = match hive.to_ascii_uppercase().as_str() {
        "HKEY_LOCAL_MACHINE" | "HKLM" => HKEY_LOCAL_MACHINE,
        "HKEY_CURRENT_USER" | "HKCU" => HKEY_CURRENT_USER,
        "HKEY_CLASSES_ROOT" | "HKCR" => HKEY_CLASSES_ROOT,
        "HKEY_USERS" | "HKU" => HKEY_USERS,
        _ => return None,
    };
    Some((RegKey::predef(h), rest))
}

pub fn open_full(full: &str) -> Option<RegKey> {
    let (root, rest) = split_hive(full)?;
    if rest.is_empty() {
        return Some(root);
    }
    root.open_subkey_with_flags(rest, KEY_READ | KEY_WOW64_64KEY).ok()
}

fn current_user_sid() -> Option<String> {
    let profile = env("USERPROFILE")?;
    let list = open_full(r"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")?;
    list.enum_keys().flatten().find(|sid| {
        list.open_subkey(sid)
            .ok()
            .and_then(|k| k.get_value::<String, _>("ProfileImagePath").ok())
            .is_some_and(|p| eq_ci(&p, &profile))
    })
}

/// UninstallerKeySearcher: the app's own Uninstall key and its Windows Installer registration keys
pub fn uninstaller_key(_ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let mut out = Vec::new();
    if let Some(rp) = t.registry_path.as_deref().filter(|p| open_full(p).is_some()) {
        let mut n = JunkItem::new(JunkKind::RegistryKey, rp, "Uninstaller key");
        n.confidence.add(cf::IS_UNINSTALLER_REGISTRY_KEY);
        out.push(n);
    }
    if t.uninstaller_kind != UninstallerKind::Msiexec {
        return out;
    }
    let Some(packed) = t.bundle_provider_key.as_deref().and_then(pack_guid) else { return out };
    let mut parents = vec![
        r"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Installer\Products".to_string(),
        r"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Installer\Features".to_string(),
        r"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Installer\Patches".to_string(),
    ];
    if let Some(sid) = current_user_sid().filter(|s| s.len() > 9) {
        let base = format!(r"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\{sid}");
        parents.extend(["Products", "Patches", "Components"].iter().map(|s| format!(r"{base}\{s}")));
    }
    for parent in parents {
        let Some(k) = open_full(&parent) else { continue };
        for name in k.enum_keys().flatten().filter(|n| n.eq_ignore_ascii_case(&packed)) {
            let mut n = JunkItem::new(JunkKind::RegistryKey, format!(r"{parent}\{name}"), "Uninstaller key");
            n.confidence.add(cf::EXPLICIT_CONNECTION);
            out.push(n);
        }
    }
    out
}

fn reg_string(key: &RegKey, name: &str) -> Option<String> {
    key.get_raw_value(name).ok().as_ref().and_then(bcu_core::registry::value_to_string)
}

/// SoftwareRegKeyScanner.TestValueForMatches
fn value_matches(key: &RegKey, value_name: &str, t: &UninstallerEntry) -> bool {
    let loc = t.install_location.as_deref();
    let in_list = |list: &[&str]| list.iter().any(|n| n.eq_ignore_ascii_case(value_name));
    let exe_dir = |v: Option<String>| v.and_then(|p| Path::new(&normalize(&p)).parent().map(|d| d.to_string_lossy().into_owned()));
    if in_list(&INSTALL_DIR_VALUES) {
        is_inside(loc, reg_string(key, value_name).as_deref(), true)
    } else if in_list(&EXE_PATH_VALUES) {
        is_inside(loc, exe_dir(reg_string(key, value_name)).as_deref(), true)
    } else if in_list(&EXE_OR_DIR_VALUES) {
        let v = reg_string(key, value_name);
        if v.as_deref().is_some_and(|p| Path::new(&normalize(p)).is_file()) {
            is_inside(loc, exe_dir(v).as_deref(), true)
        } else {
            is_inside(loc, v.as_deref(), true)
        }
    } else {
        is_inside(loc, reg_string(key, "").as_deref(), true)
    }
}

fn reg_recursive(ctx: &Context, t: &UninstallerEntry, key: &RegKey, full: &str, level: i32) -> Vec<JunkItem> {
    let mut added: Vec<JunkItem> = Vec::new();
    let mut deeper: Vec<JunkItem> = Vec::new();
    if level > -1 {
        let (dir, name) = full.rsplit_once('\\').unwrap_or(("", full));
        let mut conf = cf::generate(name, dir, level, t, |_| false);
        if t.install_location.is_some() && key.enum_values().flatten().any(|(n, _)| value_matches(key, &n, t)) {
            conf.push(cf::EXPLICIT_CONNECTION);
        }
        if !conf.is_empty() {
            let mut node = JunkItem::new(JunkKind::RegistryKey, full, "Registry");
            node.confidence.add_range(conf);
            added.push(node);
        }
    }
    if level <= 1 {
        for sub in key.enum_keys().flatten() {
            if KEY_BLACKLIST.iter().any(|b| b.eq_ignore_ascii_case(&sub)) {
                continue;
            }
            if let Ok(sk) = key.open_subkey_with_flags(&sub, KEY_READ | KEY_WOW64_64KEY) {
                deeper.extend(reg_recursive(ctx, t, &sk, &format!(r"{full}\{sub}"), level + 1));
            }
        }
    }
    let names: Vec<String> = added.iter().map(|n| n.path.rsplit('\\').next().unwrap_or("").to_string()).collect();
    for i in cf::similar_name_hits(t, ctx.all, &names) {
        added[i].confidence.add(cf::USED_BY_SIMILAR_NAMED_APP);
    }
    added.extend(deeper);
    added
}

/// SoftwareRegKeyScanner: HKLM/HKCU\SOFTWARE (+WOW64, +VirtualStore) keys named after the app or pointing to its folder
pub fn software_regkey(ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let found: Vec<JunkItem> = SOFTWARE_KEYS
        .par_iter()
        .flat_map_iter(|root| match open_full(root) {
            Some(k) => reg_recursive(ctx, t, &k, root, -1),
            None => Vec::new(),
        })
        .collect();
    let mut found = found;
    let related = related_keys(&mut found);
    found.into_iter().chain(related).collect()
}

/// SoftwareRegKeyScanner.ScanRelatedKeys: the same subkey under the other software roots.
/// Existing matches get the other node's confidence, missing-but-existing keys become new nodes.
fn related_keys(input: &mut [JunkItem]) -> Vec<JunkItem> {
    let mut out: Vec<JunkItem> = Vec::new();
    let mut merges: Vec<(usize, Vec<Record>)> = Vec::new();
    for node in input.iter() {
        let lower = node.path.to_lowercase();
        let Some(root) = [KEY_LM_WOW, KEY_CU_WOW, KEY_LM, KEY_CU]
            .into_iter()
            .find(|r| lower.starts_with(&format!(r"{}\", r.to_lowercase())))
        else {
            continue;
        };
        let rest = &node.path[root.len() + 1..];
        for other in SOFTWARE_KEYS.iter().filter(|k| **k != root) {
            let candidate = format!(r"{other}\{rest}");
            if let Some(i) = input.iter().position(|x| x.path.eq_ignore_ascii_case(&candidate)) {
                merges.push((i, node.confidence.0.clone()));
                continue;
            }
            if out.iter().any(|x| x.path.eq_ignore_ascii_case(&candidate)) {
                continue;
            }
            if open_full(&candidate).is_some() {
                let mut n = JunkItem::new(JunkKind::RegistryKey, candidate, "Registry");
                n.confidence.add_range(node.confidence.0.iter().copied());
                out.push(n);
            }
        }
    }
    for (i, recs) in merges {
        input[i].confidence.add_range(recs);
    }
    out
}
