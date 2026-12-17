// Windows Installer data read straight from the registry instead of msi.dll calls.
// Replaces MsiTools.MsiGetProductInfo / GetInstalledComponentPaths used by MsiInfoAdder.
// Layout: HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\<SID>\
//   Products\<packed product>\InstallProperties  (DisplayName, InstallLocation, LocalPackage, ...)
//   Components\<packed component>  values: <packed product> = path

use crate::registry::value_to_string;
use std::collections::HashMap;
use winreg::enums::*;
use winreg::RegKey;

const USERDATA: &str = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData";

/// Product GUID (upper-case, no braces) to packed registry form.
pub fn pack_guid(g: &str) -> Option<String> {
    let h: String = g.chars().filter(|c| c.is_ascii_hexdigit()).collect();
    if h.len() != 32 {
        return None;
    }
    let rev = |s: &str| s.chars().rev().collect::<String>();
    let swap = |s: &str| {
        s.as_bytes()
            .chunks(2)
            .map(|c| format!("{}{}", c[1] as char, c[0] as char))
            .collect::<String>()
    };
    Some(format!("{}{}{}{}", rev(&h[0..8]), rev(&h[8..12]), rev(&h[12..16]), swap(&h[16..32])).to_ascii_uppercase())
}

/// Packed registry form back to "XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX" (packing is its own inverse).
pub fn unpack_guid(packed: &str) -> Option<String> {
    let h = pack_guid(packed)?;
    Some(format!("{}-{}-{}-{}-{}", &h[0..8], &h[8..12], &h[12..16], &h[16..20], &h[20..32]))
}

/// Raw component value to a file path, like MsiGetComponentPath would return it.
/// Skips registry components ("02:\..."), WinSxS assemblies (">..."), and drive roots.
fn normalize_component_path(raw: String) -> Option<String> {
    let b = raw.as_bytes();
    if raw.len() <= 3 || b[0] == b'>' || (b[0].is_ascii_digit() && b[1].is_ascii_digit() && b[2] == b':') {
        return None;
    }
    // "C:\?Windows\..." marks shared legacy files; the real path has no '?'
    if b.len() > 4 && b[1] == b':' && b[2] == b'\\' && b[3] == b'?' {
        return Some(format!("{}{}", &raw[..3], &raw[4..]));
    }
    Some(raw)
}

#[derive(Default, Debug, Clone)]
pub struct MsiProduct {
    pub props: HashMap<String, String>,
    /// Installed file paths of the product's components (registry component paths excluded)
    pub files: Vec<String>,
}

/// All MSI products of all users, keyed by packed product code.
pub fn load_products() -> HashMap<String, MsiProduct> {
    let mut out: HashMap<String, MsiProduct> = HashMap::new();
    let Ok(ud) = RegKey::predef(HKEY_LOCAL_MACHINE).open_subkey_with_flags(USERDATA, KEY_READ | KEY_WOW64_64KEY) else {
        return out;
    };
    for sid in ud.enum_keys().filter_map(Result::ok) {
        let Ok(sk) = ud.open_subkey(&sid) else { continue };
        if let Ok(products) = sk.open_subkey("Products") {
            for packed in products.enum_keys().filter_map(Result::ok) {
                let Ok(ip) = products.open_subkey(format!(r"{packed}\InstallProperties")) else { continue };
                let p = out.entry(packed.to_ascii_uppercase()).or_default();
                for (n, v) in ip.enum_values().filter_map(Result::ok) {
                    if let Some(s) = value_to_string(&v) {
                        p.props.entry(n).or_insert(s);
                    }
                }
            }
        }
        if let Ok(comps) = sk.open_subkey("Components") {
            for c in comps.enum_keys().filter_map(Result::ok) {
                let Ok(ck) = comps.open_subkey(&c) else { continue };
                for (prod, v) in ck.enum_values().filter_map(Result::ok) {
                    let Some(path) = value_to_string(&v).and_then(normalize_component_path) else { continue };
                    out.entry(prod.to_ascii_uppercase()).or_default().files.push(path);
                }
            }
        }
    }
    out
}

/// Component file paths of every MSI product, keyed by product code, read in one registry pass.
/// Replaces MsiTools' component lookup (thousands of msi.dll calls). Like MsiGetComponentPath, only paths
/// that exist are kept.
pub fn product_files() -> HashMap<String, Vec<String>> {
    use rayon::prelude::*;
    let Ok(ud) = RegKey::predef(HKEY_LOCAL_MACHINE).open_subkey_with_flags(USERDATA, KEY_READ | KEY_WOW64_64KEY) else {
        return HashMap::new();
    };
    // Full paths of the component keys (~25k on a dev machine), then read in parallel. RegKey is not Sync,
    // so every task opens its own key from HKLM.
    let names: Vec<String> = ud
        .enum_keys()
        .filter_map(Result::ok)
        .filter_map(|sid| {
            let path = format!(r"{USERDATA}\{sid}\Components");
            let comps = ud.open_subkey(format!(r"{sid}\Components")).ok()?;
            Some(comps.enum_keys().filter_map(Result::ok).map(|c| format!(r"{path}\{c}")).collect::<Vec<_>>())
        })
        .flatten()
        .collect();
    let pairs: Vec<(String, String)> = names
        .par_iter()
        .flat_map_iter(|key| {
            let hklm = RegKey::predef(HKEY_LOCAL_MACHINE);
            let values = hklm.open_subkey_with_flags(key, KEY_READ | KEY_WOW64_64KEY).map(|ck| ck.enum_values().filter_map(Result::ok).collect::<Vec<_>>());
            values
                .unwrap_or_default()
                .into_iter()
                .filter_map(|(prod, v)| Some((prod, value_to_string(&v).and_then(normalize_component_path)?)))
        })
        .collect();
    let existing = existing_paths(pairs.iter().map(|(_, p)| p.as_str()));
    let mut out: HashMap<String, Vec<String>> = HashMap::new();
    for (packed, path) in pairs {
        if !existing.contains(&path_key(&path)) {
            continue;
        }
        if let Some(guid) = unpack_guid(&packed) {
            out.entry(guid).or_default().push(path);
        }
    }
    out
}

/// Case-insensitive key of a file or folder path ("C:\dir\" and "C:\dir" are the same folder).
fn path_key(path: &str) -> String {
    path.trim_end_matches('\\').to_lowercase()
}

/// Keys of the given paths that exist. Lists each parent folder once instead of checking every path:
/// MSI products often register thousands of files in a few folders.
fn existing_paths<'a>(paths: impl Iterator<Item = &'a str>) -> std::collections::HashSet<String> {
    use rayon::prelude::*;
    let mut parents: Vec<String> = paths
        .filter_map(|p| p.trim_end_matches('\\').rsplit_once('\\').map(|(dir, _)| dir.to_string()))
        .collect();
    parents.sort_unstable_by_key(|d| d.to_lowercase());
    parents.dedup_by(|a, b| a.eq_ignore_ascii_case(b));
    parents
        .par_iter()
        .flat_map_iter(|dir| {
            // "C:" alone would list the current folder of drive C
            let listed = if dir.ends_with(':') { format!(r"{dir}\") } else { dir.clone() };
            let base = path_key(dir);
            std::fs::read_dir(listed)
                .into_iter()
                .flatten()
                .filter_map(Result::ok)
                .map(move |e| format!(r"{base}\{}", e.file_name().to_string_lossy().to_lowercase()))
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn component_paths() {
        assert_eq!(normalize_component_path(r"C:\?Windows\SysWOW64\a.dll".into()).as_deref(), Some(r"C:\Windows\SysWOW64\a.dll"));
        assert_eq!(normalize_component_path(r"02:\SOFTWARE\x".into()), None);
        assert_eq!(normalize_component_path(r">\policy.9.0".into()), None);
        assert_eq!(normalize_component_path(r"C:\".into()), None);
        assert_eq!(normalize_component_path(r"C:\App\a.exe".into()).as_deref(), Some(r"C:\App\a.exe"));
    }

    #[test]
    fn existing_paths_by_folder_listing() {
        let dir = std::env::temp_dir().join("ouro-msi-test");
        std::fs::create_dir_all(dir.join("Sub")).unwrap();
        std::fs::write(dir.join("App.exe"), b"").unwrap();
        let d = dir.to_string_lossy().to_string();
        let present = format!(r"{d}\app.EXE");
        let missing = format!(r"{d}\gone.exe");
        let folder = format!(r"{d}\Sub\");
        let set = existing_paths([present.as_str(), missing.as_str(), folder.as_str()].into_iter());
        assert!(set.contains(&path_key(&present)));
        assert!(set.contains(&path_key(&folder)));
        assert!(!set.contains(&path_key(&missing)));
        std::fs::remove_dir_all(&dir).unwrap();
    }

    #[test]
    fn pack() {
        assert_eq!(
            pack_guid("90160000-008C-0000-1000-0000000FF1CE").as_deref(),
            Some("00006109C80000000100000000F01FEC")
        );
        assert_eq!(
            unpack_guid("00006109C80000000100000000F01FEC").as_deref(),
            Some("90160000-008C-0000-1000-0000000FF1CE")
        );
    }
}
