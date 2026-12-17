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
    fn pack() {
        assert_eq!(
            pack_guid("90160000-008C-0000-1000-0000000FF1CE").as_deref(),
            Some("00006109C80000000100000000F01FEC")
        );
    }
}
