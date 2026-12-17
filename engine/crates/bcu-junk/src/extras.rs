// Ports of the smaller scanners: PrefetchScanner, WerScanner, EventLogScanner, FirewallRuleScanner,
// AppCompatFlagScanner, ShortcutJunk, and a Run-key startup scanner (BCU gets these from its startup manager).

use crate::confidence as cf;
use crate::paths::{env, eq_ci, is_inside, normalize};
use crate::scanners::{open_full, Context};
use crate::{lnk, JunkItem, JunkKind};
use bcu_core::{UninstallerEntry, UninstallerKind};
use std::collections::HashSet;
use std::path::Path;

/// Stand-in for BCU's SortedExecutables: .exe files in the install folder, up to 2 levels deep.
/// shortcut: no relevance sorting (only exact file names are compared), upgrade if a scanner needs ranking.
pub fn executables(e: &UninstallerEntry) -> Vec<String> {
    fn walk(dir: &Path, depth: u32, out: &mut Vec<String>) {
        let Ok(rd) = std::fs::read_dir(dir) else { return };
        for d in rd.flatten() {
            if out.len() >= 300 {
                return;
            }
            let p = d.path();
            if p.is_dir() {
                if depth < 2 {
                    walk(&p, depth + 1, out);
                }
            } else if p.extension().is_some_and(|x| x.eq_ignore_ascii_case("exe")) {
                out.push(p.to_string_lossy().into_owned());
            }
        }
    }
    let mut out = Vec::new();
    if let Some(loc) = e.install_location.as_deref().filter(|l| Path::new(l).is_dir()) {
        walk(Path::new(loc), 0, &mut out);
    }
    out
}

fn file_names(paths: &[String]) -> Vec<String> {
    paths
        .iter()
        .filter_map(|p| Path::new(p).file_name().map(|n| n.to_string_lossy().to_lowercase()))
        .collect()
}

pub fn prefetch(ctx: &Context, t: &UninstallerEntry, exes: &[String]) -> Vec<JunkItem> {
    let Some(win) = env("WINDIR") else { return vec![] };
    let Ok(rd) = std::fs::read_dir(Path::new(&win).join("Prefetch")) else { return vec![] };
    let targets: HashSet<String> = file_names(exes).into_iter().collect();
    if targets.is_empty() {
        return vec![];
    }
    let others: HashSet<String> = ctx
        .all
        .iter()
        .filter(|e| e.registry_path != t.registry_path)
        .flat_map(|e| match &e.sorted_executables {
            // From the C# bridge: same data BCU compares against
            Some(list) => list.clone(),
            None if e.install_location.is_some() && e.install_location != t.install_location => e
                .uninstall_string
                .as_deref()
                .and_then(bcu_core::cmdline::split_command)
                .map(|(f, _)| vec![f])
                .unwrap_or_default(),
            None => vec![],
        })
        .filter_map(|f| Path::new(&f).file_name().map(|n| n.to_string_lossy().to_lowercase()))
        .collect();
    rd.flatten()
        .filter_map(|d| {
            let name = d.file_name().to_string_lossy().into_owned();
            if !name.to_lowercase().ends_with(".pf") {
                return None;
            }
            let app = name[..name.rfind('-')?].to_lowercase();
            if !app.ends_with(".exe") || !targets.contains(&app) {
                return None;
            }
            let mut n = JunkItem::new(JunkKind::File, d.path().to_string_lossy(), "Prefetch");
            n.confidence.add(cf::EXPLICIT_CONNECTION);
            if others.contains(&app) {
                n.confidence.add(cf::USED_BY_SIMILAR_NAMED_APP);
            }
            if is_windows_program(&win, &app) {
                n.confidence.add(cf::NAME_USED_BY_WINDOWS);
            }
            if GENERIC_EXES.contains(&app.as_str()) {
                n.confidence.add(cf::GENERIC_FILE_NAME);
            }
            Some(n)
        })
        .collect()
}

pub fn wer_reports(exes: &[String]) -> Vec<JunkItem> {
    let names = file_names(exes);
    if names.is_empty() {
        return vec![];
    }
    let mut out = Vec::new();
    for base in ["ProgramData", "LOCALAPPDATA"].iter().filter_map(|v| env(v)) {
        for sub in [r"Microsoft\Windows\WER\ReportArchive", r"Microsoft\Windows\WER\ReportQueue"] {
            let Ok(rd) = std::fs::read_dir(Path::new(&base).join(sub)) else { continue };
            for d in rd.flatten().filter(|d| d.path().is_dir()) {
                let dn = d.file_name().to_string_lossy().into_owned();
                let lower = dn.to_lowercase();
                let Some(i) = lower.rfind("appcrash_").filter(|&i| i > 0) else { continue };
                let start = i + "appcrash_".len();
                let Some(len) = lower[start..].find('_').filter(|&l| l > 1) else { continue };
                let exe = &lower[start..start + len];
                if names.iter().any(|n| n.starts_with(exe)) {
                    let mut n = JunkItem::new(JunkKind::Directory, d.path().to_string_lossy(), "Error reports");
                    n.confidence.add(cf::EXPLICIT_CONNECTION);
                    out.push(n);
                }
            }
        }
    }
    out
}

fn dir_of(p: &str) -> Option<String> {
    Path::new(&normalize(p)).parent().map(|d| d.to_string_lossy().into_owned())
}

pub fn event_log(ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let Some(loc) = t.install_location.as_deref() else { return vec![] };
    let root = r"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\EventLog\Application";
    let Some(key) = open_full(root) else { return vec![] };
    let mut out = Vec::new();
    for name in key.enum_keys().flatten() {
        let m = cf::match_to_product_name(t, &name);
        if !(0..3).contains(&m) {
            continue;
        }
        let Ok(sub) = key.open_subkey(&name) else { continue };
        let Some(exe_dir) = sub.get_value::<String, _>("EventMessageFile").ok().as_deref().and_then(dir_of) else { continue };
        if !is_inside(Some(loc), Some(&exe_dir), false) {
            continue;
        }
        let mut n = JunkItem::new(JunkKind::RegistryKey, format!(r"{root}\{name}"), "Event log");
        n.confidence.add(cf::PRODUCT_NAME_PERFECT_MATCH);
        let used = ctx
            .all
            .iter()
            .filter(|e| e.registry_path != t.registry_path)
            .any(|e| is_inside(e.install_location.as_deref(), Some(&exe_dir), false));
        if used {
            n.confidence.add(cf::DIRECTORY_STILL_USED);
        }
        out.push(n);
    }
    out
}

fn starts_with_ci(s: &str, prefix: &str) -> bool {
    s.len() >= prefix.len() && s.is_char_boundary(prefix.len()) && s[..prefix.len()].eq_ignore_ascii_case(prefix)
}

pub fn firewall_rules(t: &UninstallerEntry) -> Vec<JunkItem> {
    let Some(loc) = t.install_location.as_deref().map(normalize).filter(|l| !l.is_empty()) else { return vec![] };
    let root = r"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
    let Some(key) = open_full(root) else { return vec![] };
    let mut out = Vec::new();
    for (name, v) in key.enum_values().flatten() {
        let Some(rule) = bcu_core::registry::value_to_string(&v) else { continue };
        let lower = rule.to_lowercase();
        let Some(i) = lower.find("|app=") else { continue };
        let start = i + 5;
        let Some(len) = rule[start..].find('|').filter(|&l| l > 0) else { continue };
        let app = lnk_expand(&rule[start..start + len]);
        if starts_with_ci(&app, &loc) {
            let mut n = JunkItem::new(JunkKind::RegistryValue, root, "Firewall rule");
            n.value = Some(name);
            n.confidence.add(cf::EXPLICIT_CONNECTION);
            out.push(n);
        }
    }
    out
}

fn lnk_expand(s: &str) -> String {
    // Reuse the .lnk env expansion (same %VAR% semantics as Environment.ExpandEnvironmentVariables)
    lnk::expand_env(s)
}

pub fn app_compat(t: &UninstallerEntry) -> Vec<JunkItem> {
    let Some(loc) = t.install_location.as_deref().map(normalize).filter(|l| !l.is_empty()) else { return vec![] };
    let mut out = Vec::new();
    for base in [
        r"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags",
        r"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags",
    ] {
        for sub in ["Layers", r"Compatibility Assistant\Store"] {
            let path = format!(r"{base}\{sub}");
            let Some(key) = open_full(&path) else { continue };
            for (name, _) in key.enum_values().flatten() {
                if starts_with_ci(&name, &loc) {
                    let mut n = JunkItem::new(JunkKind::RegistryValue, path.clone(), "App compatibility");
                    n.value = Some(name);
                    n.confidence.add(cf::EXPLICIT_CONNECTION);
                    out.push(n);
                }
            }
        }
    }
    out
}

/// Run / RunOnce values whose command points inside the install folder
pub fn startup_run_keys(t: &UninstallerEntry) -> Vec<JunkItem> {
    let Some(loc) = t.install_location.as_deref().filter(|l| !l.trim().is_empty()) else { return vec![] };
    let mut out = Vec::new();
    for hive in ["HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER"] {
        for sub in [
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
            r"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
            r"SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\Run",
            r"SOFTWARE\Wow6432Node\Microsoft\Windows\CurrentVersion\RunOnce",
        ] {
            let path = format!(r"{hive}\{sub}");
            let Some(key) = open_full(&path) else { continue };
            for (name, v) in key.enum_values().flatten() {
                let Some(cmd) = bcu_core::registry::value_to_string(&v) else { continue };
                let Some((file, _)) = bcu_core::cmdline::split_command(&lnk_expand(&cmd)) else { continue };
                if is_inside(Some(loc), Some(&file), true) {
                    let mut n = JunkItem::new(JunkKind::RegistryValue, path.clone(), "Startup");
                    n.value = Some(name);
                    n.confidence.add(cf::EXPLICIT_CONNECTION);
                    out.push(n);
                }
            }
        }
    }
    out
}

struct Shortcut {
    file: String,
    target: String,
}

fn shortcuts() -> Vec<Shortcut> {
    fn collect(dir: &Path, recursive: bool, out: &mut Vec<String>) {
        let Ok(rd) = std::fs::read_dir(dir) else { return };
        for d in rd.flatten() {
            let p = d.path();
            if p.is_dir() {
                if recursive {
                    collect(&p, true, out);
                }
            } else if p.extension().is_some_and(|x| x.eq_ignore_ascii_case("lnk")) {
                out.push(p.to_string_lossy().into_owned());
            }
        }
    }
    let mut files = Vec::new();
    if let Some(a) = env("APPDATA") {
        collect(&Path::new(&a).join(r"Microsoft\Windows\Start Menu\Programs"), true, &mut files);
    }
    if let Some(pd) = env("ProgramData") {
        collect(&Path::new(&pd).join(r"Microsoft\Windows\Start Menu\Programs"), true, &mut files);
    }
    if let Some(u) = env("USERPROFILE") {
        collect(&Path::new(&u).join("Desktop"), false, &mut files);
    }
    if let Some(p) = env("PUBLIC") {
        collect(&Path::new(&p).join("Desktop"), false, &mut files);
    }
    let win = env("WINDIR").unwrap_or_default();
    let own = std::env::current_exe().ok().and_then(|p| p.parent().map(|d| d.to_string_lossy().into_owned()));
    let mut seen = HashSet::new();
    files
        .into_iter()
        .filter(|f| seen.insert(f.to_lowercase()))
        .filter_map(|file| {
            let target = lnk::resolve(Path::new(&file))?;
            if target.is_empty() || is_inside(Some(&win), Some(&target), true) || is_inside(own.as_deref(), Some(&target), true) {
                return None;
            }
            Some(Shortcut { file, target })
        })
        .collect()
}

/// ShortcutJunk: Start Menu / Desktop shortcuts pointing into the app's folders
pub fn shortcut_junk(ctx: &Context, t: &UninstallerEntry) -> Vec<JunkItem> {
    let links = shortcuts();
    let full = t.uninstall_string.as_deref().and_then(bcu_core::cmdline::split_command).map(|(f, _)| f);
    let mut results: Vec<JunkItem> = Vec::new();

    let pointing = |sel: &dyn Fn(&UninstallerEntry) -> Option<String>, explicit: bool, results: &mut Vec<JunkItem>| {
        let Some(target) = sel(t).filter(|s| !s.is_empty()) else { return };
        let safe = !ctx
            .all
            .iter()
            .filter(|e| e.registry_path != t.registry_path)
            .any(|e| sel(e).is_some_and(|x| eq_ci(&x, &target)));
        let tl = target.to_lowercase();
        for l in links.iter().filter(|l| l.target.to_lowercase().contains(&tl)) {
            if results.iter().any(|r| eq_ci(&r.path, &l.file)) {
                continue;
            }
            let mut n = JunkItem::new(JunkKind::File, l.file.clone(), "Shortcut");
            if explicit {
                n.confidence.add(cf::EXPLICIT_CONNECTION);
            }
            if !safe {
                n.confidence.add(cf::DIRECTORY_STILL_USED);
            }
            results.push(n);
        }
    };

    pointing(&|e: &UninstallerEntry| e.install_location.clone(), true, &mut results);
    if t.uninstaller_kind == UninstallerKind::Steam {
        let app_id: String = t.registry_key_name.as_deref().unwrap_or("").chars().filter(char::is_ascii_digit).collect();
        if !app_id.is_empty() {
            for l in links.iter().filter(|l| l.target.contains(&app_id) && l.target.to_lowercase().contains("steam")) {
                results.push(JunkItem::new(JunkKind::File, l.file.clone(), "Shortcut"));
            }
        }
    } else {
        let full_c = full.clone();
        pointing(
            &move |e: &UninstallerEntry| {
                if std::ptr::eq(e, t) {
                    full_c.clone()
                } else {
                    e.uninstall_string.as_deref().and_then(bcu_core::cmdline::split_command).map(|(f, _)| f)
                }
            },
            true,
            &mut results,
        );
        pointing(&|e: &UninstallerEntry| e.uninstaller_location.clone(), false, &mut results);
    }
    // Remove shortcuts we aren't sure about (no name match and no explicit connection)
    results.retain_mut(|n| {
        let name = Path::new(&n.path).file_stem().map(|s| s.to_string_lossy().into_owned()).unwrap_or_default();
        n.confidence.add_range(cf::generate(&name, "", 0, t, |_| false));
        !n.confidence.0.is_empty()
    });
    results
}

fn is_windows_program(windir: &str, exe: &str) -> bool {
    ["System32", "SysWOW64", ""].iter().any(|d| Path::new(windir).join(d).join(exe).is_file())
}

const GENERIC_EXES: [&str; 12] = [
    "setup.exe", "install.exe", "installer.exe", "uninstall.exe", "uninst.exe", "unins000.exe", "update.exe",
    "updater.exe", "launcher.exe", "helper.exe", "crashpad_handler.exe", "crashreporter.exe",
];

/// SteamFactory's IJunkCreator: downloading/shadercache/temp folders of the game in its Steam library
pub fn steam_temp(t: &UninstallerEntry) -> Vec<JunkItem> {
    if t.uninstaller_kind != UninstallerKind::Steam {
        return vec![];
    }
    let Some(loc) = t.install_location.as_deref() else { return vec![] };
    let d = Path::new(loc);
    let app_id: String = t.registry_key_name.as_deref().unwrap_or("").chars().filter(char::is_ascii_digit).collect();
    let (Some(common), false) = (d.parent(), app_id.is_empty()) else { return vec![] };
    if !common.file_name().is_some_and(|n| n.eq_ignore_ascii_case("common")) {
        return vec![];
    }
    let Some(steamapps) = common.parent() else { return vec![] };
    ["downloading", "shadercache", "temp"]
        .iter()
        .map(|f| steamapps.join(f).join(&app_id))
        .filter(|p| p.is_dir())
        .map(|p| {
            let mut n = JunkItem::new(JunkKind::Directory, p.to_string_lossy(), "Steam");
            n.confidence.add(cf::EXPLICIT_CONNECTION);
            n.confidence.add(cf::STEAM_TEMP_FOLDER);
            n
        })
        .collect()
}
