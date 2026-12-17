// Folder lists from UninstallToolsGlobalConfig and PathTools helpers.

use std::collections::HashSet;
use std::path::Path;

pub fn env(name: &str) -> Option<String> {
    std::env::var(name).ok().filter(|s| !s.is_empty())
}

/// Trim quotes, whitespace and trailing slashes; use backslashes
pub fn normalize(p: &str) -> String {
    let t = p.trim().trim_matches('"').trim().replace('/', "\\");
    let s = t.trim_end_matches('\\');
    if s.len() == 2 && s.ends_with(':') {
        format!("{s}\\")
    } else {
        s.to_string()
    }
}

pub fn eq_ci(a: &str, b: &str) -> bool {
    normalize(a).eq_ignore_ascii_case(&normalize(b))
}

/// PathTools.SubPathIsInsideBasePath(base, sub, true, includeExactMatch)
pub fn is_inside(base: Option<&str>, sub: Option<&str>, include_exact: bool) -> bool {
    let (Some(b), Some(s)) = (base, sub) else { return false };
    let (b, s) = (normalize(b).to_lowercase(), normalize(s).to_lowercase());
    if b.is_empty() || s.is_empty() {
        return false;
    }
    s.starts_with(&format!("{b}\\")) || (include_exact && s == b)
}

pub fn program_files() -> Vec<String> {
    let mut v: Vec<String> = ["ProgramW6432", "ProgramFiles", "ProgramFiles(x86)"]
        .iter()
        .filter_map(|n| env(n))
        .map(|p| normalize(&p))
        .collect();
    v.dedup_by(|a, b| a.eq_ignore_ascii_case(b));
    let mut seen = HashSet::new();
    v.retain(|p| seen.insert(p.to_lowercase()));
    v
}

/// UninstallToolsGlobalConfig.JunkSearchDirs
pub fn junk_search_dirs() -> Vec<String> {
    let mut v = Vec::new();
    if let Some(a) = env("APPDATA") {
        v.push(format!(r"{a}\Microsoft\Windows\Start Menu\Programs"));
        v.push(a);
    }
    if let Some(pd) = env("ProgramData") {
        v.push(format!(r"{pd}\Microsoft\Windows\Start Menu\Programs"));
        v.push(pd);
    }
    if let Some(l) = env("LOCALAPPDATA") {
        if let Some(parent) = Path::new(&l).parent() {
            let low = parent.join("LocalLow");
            if low.is_dir() {
                v.push(low.to_string_lossy().into_owned());
            }
        }
        let vs = Path::new(&l).join("VirtualStore");
        if let Ok(rd) = std::fs::read_dir(&vs) {
            v.extend(rd.flatten().filter(|d| d.path().is_dir()).map(|d| d.path().to_string_lossy().into_owned()));
        }
        v.push(l);
    }
    v.extend(program_files());
    let mut seen = HashSet::new();
    v.into_iter()
        .map(|p| normalize(&p))
        .filter(|p| Path::new(p).is_dir() && seen.insert(p.to_lowercase()))
        .collect()
}

/// Approximation of BCU's CSIDL + KnownFolders list (lower-case, normalized)
pub fn known_folders() -> HashSet<String> {
    let mut v: Vec<String> = [
        "APPDATA", "LOCALAPPDATA", "ProgramData", "USERPROFILE", "PUBLIC", "ProgramFiles", "ProgramW6432",
        "ProgramFiles(x86)", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "WINDIR",
        "SystemRoot", "TEMP", "TMP", "ALLUSERSPROFILE", "SystemDrive",
    ]
    .iter()
    .filter_map(|n| env(n))
    .collect();
    if let Some(u) = env("USERPROFILE") {
        for sub in [
            "Desktop", "Documents", "Downloads", "Music", "Pictures", "Videos", "Favorites", "Links", "Saved Games",
            "Contacts", "Searches", r"AppData\LocalLow",
        ] {
            v.push(format!(r"{u}\{sub}"));
        }
    }
    for (var, subs) in [
        ("APPDATA", &[r"Microsoft\Windows\Start Menu", r"Microsoft\Windows\Start Menu\Programs", r"Microsoft\Windows\Start Menu\Programs\Startup", r"Microsoft\Windows\SendTo", r"Microsoft\Windows\Recent", r"Microsoft\Windows\Templates"][..]),
        ("ProgramData", &[r"Microsoft\Windows\Start Menu", r"Microsoft\Windows\Start Menu\Programs", r"Microsoft\Windows\Start Menu\Programs\Startup", r"Microsoft\Windows\Templates"][..]),
        ("PUBLIC", &["Desktop", "Documents", "Downloads", "Music", "Pictures", "Videos"][..]),
        ("WINDIR", &["System32", "SysWOW64", "Fonts", "Resources"][..]),
    ] {
        if let Some(base) = env(var) {
            v.extend(subs.iter().map(|s| format!(r"{base}\{s}")));
        }
    }
    v.into_iter().map(|p| normalize(&p).to_lowercase()).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn inside() {
        assert!(is_inside(Some(r"C:\Program Files\App"), Some(r"C:\Program Files\App\bin\a.exe"), true));
        assert!(is_inside(Some(r"C:\Program Files\App\"), Some(r#""C:\Program Files\App""#), true));
        assert!(!is_inside(Some(r"C:\Program Files\App"), Some(r"C:\Program Files\App"), false));
        assert!(!is_inside(Some(r"C:\Program Files\App"), Some(r"C:\Program Files\Application"), true));
        assert!(!is_inside(None, Some(r"C:\x"), true));
    }
}
