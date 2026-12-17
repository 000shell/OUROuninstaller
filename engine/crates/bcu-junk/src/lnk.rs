// Minimal .lnk (MS-SHLLINK) target reader, replaces WindowsTools.ResolveShortcut (IShellLink).
// Reads LinkInfo local base path + suffix, else the EnvironmentVariableDataBlock, else the relative path.

use std::path::Path;

const HAS_ID_LIST: u32 = 0x1;
const HAS_LINK_INFO: u32 = 0x2;
const HAS_NAME: u32 = 0x4;
const HAS_RELATIVE_PATH: u32 = 0x8;
const HAS_WORKING_DIR: u32 = 0x10;
const HAS_ARGUMENTS: u32 = 0x20;
const HAS_ICON_LOCATION: u32 = 0x40;
const IS_UNICODE: u32 = 0x80;
const ENV_BLOCK_SIG: u32 = 0xA000_0001;

fn u16_at(b: &[u8], o: usize) -> Option<u16> {
    Some(u16::from_le_bytes(b.get(o..o + 2)?.try_into().ok()?))
}

fn u32_at(b: &[u8], o: usize) -> Option<u32> {
    Some(u32::from_le_bytes(b.get(o..o + 4)?.try_into().ok()?))
}

fn ansi_z(b: &[u8], o: usize) -> Option<String> {
    let s = b.get(o..)?;
    let end = s.iter().position(|&c| c == 0)?;
    Some(String::from_utf8_lossy(&s[..end]).into_owned())
}

fn utf16_z(b: &[u8], o: usize) -> Option<String> {
    let s = b.get(o..)?;
    let w: Vec<u16> = s.chunks_exact(2).map(|c| u16::from_le_bytes([c[0], c[1]])).take_while(|&c| c != 0).collect();
    Some(String::from_utf16_lossy(&w))
}

pub fn expand_env(s: &str) -> String {
    let mut out = String::new();
    let mut rest = s;
    while let Some(i) = rest.find('%') {
        out.push_str(&rest[..i]);
        let after = &rest[i + 1..];
        match after.find('%') {
            Some(j) => {
                match std::env::var(&after[..j]) {
                    Ok(v) => out.push_str(&v),
                    Err(_) => {
                        out.push('%');
                        out.push_str(&after[..j]);
                        out.push('%');
                    }
                }
                rest = &after[j + 1..];
            }
            None => {
                out.push_str(&rest[i..]);
                rest = "";
            }
        }
    }
    out.push_str(rest);
    out
}

/// Target path of a shell link, parsed from raw bytes. `lnk_dir` resolves relative paths.
pub fn parse_target(b: &[u8], lnk_dir: Option<&Path>) -> Option<String> {
    if u32_at(b, 0)? != 0x4C {
        return None;
    }
    let flags = u32_at(b, 0x14)?;
    let mut o = 0x4C;
    if flags & HAS_ID_LIST != 0 {
        o += 2 + u16_at(b, o)? as usize;
    }
    let mut target = None;
    if flags & HAS_LINK_INFO != 0 {
        let li = o;
        let size = u32_at(b, li)? as usize;
        let header = u32_at(b, li + 4)? as usize;
        let li_flags = u32_at(b, li + 8)?;
        if li_flags & 1 != 0 {
            let base = if header >= 0x24 {
                utf16_z(b, li + u32_at(b, li + 0x1C)? as usize)
            } else {
                ansi_z(b, li + u32_at(b, li + 0x10)? as usize)
            };
            let suffix = if header >= 0x24 {
                utf16_z(b, li + u32_at(b, li + 0x20)? as usize)
            } else {
                ansi_z(b, li + u32_at(b, li + 0x18)? as usize)
            };
            if let Some(base) = base.filter(|s| !s.is_empty()) {
                let suffix = suffix.unwrap_or_default();
                target = Some(if suffix.is_empty() || base.ends_with('\\') {
                    format!("{base}{suffix}")
                } else {
                    format!(r"{base}\{suffix}")
                });
            }
        }
        o = li + size;
    }
    // StringData: NAME, RELATIVE_PATH, WORKING_DIR, ARGUMENTS, ICON_LOCATION
    let unicode = flags & IS_UNICODE != 0;
    let mut relative = None;
    for (flag, keep) in [
        (HAS_NAME, false),
        (HAS_RELATIVE_PATH, true),
        (HAS_WORKING_DIR, false),
        (HAS_ARGUMENTS, false),
        (HAS_ICON_LOCATION, false),
    ] {
        if flags & flag == 0 {
            continue;
        }
        let n = u16_at(b, o)? as usize;
        let bytes = if unicode { n * 2 } else { n };
        if keep {
            let raw = b.get(o + 2..o + 2 + bytes)?;
            relative = Some(if unicode {
                String::from_utf16_lossy(&raw.chunks_exact(2).map(|c| u16::from_le_bytes([c[0], c[1]])).collect::<Vec<_>>())
            } else {
                String::from_utf8_lossy(raw).into_owned()
            });
        }
        o += 2 + bytes;
    }
    if target.is_some() {
        return target;
    }
    // ExtraData blocks: look for the environment variable target
    while let (Some(size), Some(sig)) = (u32_at(b, o), u32_at(b, o + 4)) {
        if size < 4 {
            break;
        }
        if sig == ENV_BLOCK_SIG {
            if let Some(t) = utf16_z(b, o + 8 + 260).filter(|s| !s.is_empty()).or_else(|| ansi_z(b, o + 8)) {
                return Some(expand_env(&t));
            }
        }
        o += size as usize;
    }
    let rel = relative?;
    let dir = lnk_dir?;
    Some(dir.join(rel).to_string_lossy().into_owned())
}

pub fn resolve(lnk: &Path) -> Option<String> {
    let bytes = std::fs::read(lnk).ok()?;
    parse_target(&bytes, lnk.parent())
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Header + LinkInfo (ANSI) pointing to C:\Apps\Tool\tool.exe
    fn sample() -> Vec<u8> {
        let mut b = vec![0u8; 0x4C];
        b[0] = 0x4C;
        b[0x14..0x18].copy_from_slice(&(HAS_LINK_INFO).to_le_bytes());
        let base = b"C:\\Apps\\Tool\\tool.exe\0";
        let header = 0x1C_u32;
        let base_off = header;
        let suffix_off = base_off + base.len() as u32;
        let size = suffix_off + 1;
        let mut li = Vec::new();
        for v in [size, header, 1, 0, base_off, 0, suffix_off] {
            li.extend_from_slice(&v.to_le_bytes());
        }
        li.extend_from_slice(base);
        li.push(0);
        b.extend(li);
        b
    }

    #[test]
    fn link_info_target() {
        assert_eq!(parse_target(&sample(), None).as_deref(), Some(r"C:\Apps\Tool\tool.exe"));
    }

    #[test]
    fn rejects_garbage() {
        assert_eq!(parse_target(b"not a link", None), None);
    }

    #[test]
    fn env_expand() {
        std::env::set_var("BCU_TEST_DIR", r"C:\X");
        assert_eq!(expand_env(r"%BCU_TEST_DIR%\a.exe"), r"C:\X\a.exe");
        assert_eq!(expand_env(r"%NOPE_NOT_SET%\a"), r"%NOPE_NOT_SET%\a");
    }
}
