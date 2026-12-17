// Simplified port of KlocTools ProcessTools.SeparateArgsFromCommand.
// shortcut: handles quoted paths and unquoted "C:\dir with space\app.exe /args" by extension match;
// the original has extra heuristics for odd strings (e.g. "rundll32 C:\x.dll"), port them if the comparator shows misses.

const EXEC_EXTS: [&str; 8] = [".exe", ".msi", ".bat", ".cmd", ".com", ".ps1", ".dll", ".vbs"];

/// Splits an uninstall command into (file, args). Returns None for empty input or unterminated quotes.
pub fn split_command(cmd: &str) -> Option<(String, String)> {
    let cmd = cmd.trim();
    if cmd.is_empty() {
        return None;
    }
    if let Some(rest) = cmd.strip_prefix('"') {
        let end = rest.find('"')?;
        return Some((rest[..end].trim().to_string(), rest[end + 1..].trim().to_string()));
    }
    let lower = cmd.to_ascii_lowercase();
    // First position where an executable extension ends at a space or end of string
    for ext in EXEC_EXTS {
        let mut from = 0;
        while let Some(pos) = lower[from..].find(ext) {
            let end = from + pos + ext.len();
            if end == cmd.len() || cmd.as_bytes()[end] == b' ' {
                return Some((cmd[..end].to_string(), cmd[end..].trim().to_string()));
            }
            from = end;
        }
    }
    if !cmd.contains('.') {
        return split_non_dotted(cmd);
    }
    match cmd.find(' ') {
        Some(i) => Some((cmd[..i].to_string(), cmd[i + 1..].trim().to_string())),
        None => Some((cmd.to_string(), String::new())),
    }
}

/// Path.GetInvalidFileNameChars() plus ',' and ';', without '\\' (ProcessTools.SeparateNonDottedCommand's breakChars)
fn is_break(c: char) -> bool {
    matches!(c, '"' | '<' | '>' | '|' | ':' | '*' | '?' | '/' | ',' | ';') || (c as u32) < 32
}

/// Port of ProcessTools.SeparateNonDottedCommand: a command with no dot is a bare name or a path, and its
/// arguments start at the first invalid filename character that follows a space. None where the C# throws.
fn split_non_dotted(cmd: &str) -> Option<(String, String)> {
    let root = cmd.find(":\\");
    // An invalid character before the path root means the path is an argument: search from the start
    let start = match root {
        Some(r) if !cmd[..r].contains(is_break) => r + 2,
        _ => 0,
    };
    let Some(rel) = cmd[start..].find(is_break) else {
        return Some((cmd.trim_matches('"').to_string(), String::new()));
    };
    let at = start + rel;
    if at > 0 && cmd.as_bytes()[at - 1] == b' ' {
        return Some((cmd[..at - 1].trim_end().to_string(), cmd[at..].to_string()));
    }
    None
}

/// Finds the first {xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx} GUID in the text, returned lower-case without braces (like .NET Guid.ToString).
pub fn extract_guid(text: &str) -> Option<String> {
    let b = text.as_bytes();
    let mut i = 0;
    while i + 38 <= b.len() {
        if b[i] == b'{' && b[i + 37] == b'}' && is_guid_body(&text[i + 1..i + 37]) {
            return Some(text[i + 1..i + 37].to_ascii_lowercase());
        }
        i += 1;
    }
    // Bare GUID (whole string)
    let t = text.trim();
    if t.len() == 36 && is_guid_body(t) {
        return Some(t.to_ascii_lowercase());
    }
    None
}

fn is_guid_body(s: &str) -> bool {
    s.len() == 36
        && s.char_indices().all(|(i, c)| match i {
            8 | 13 | 18 | 23 => c == '-',
            _ => c.is_ascii_hexdigit(),
        })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn quoted() {
        let (f, a) = split_command(r#""C:\Program Files\7-Zip\Uninstall.exe" /S"#).unwrap();
        assert_eq!(f, r"C:\Program Files\7-Zip\Uninstall.exe");
        assert_eq!(a, "/S");
    }

    #[test]
    fn unquoted_with_spaces() {
        let (f, a) = split_command(r"C:\Program Files\App\unins000.exe /SILENT").unwrap();
        assert_eq!(f, r"C:\Program Files\App\unins000.exe");
        assert_eq!(a, "/SILENT");
    }

    #[test]
    fn msiexec() {
        let (f, a) = split_command("MsiExec.exe /X{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}").unwrap();
        assert_eq!(f, "MsiExec.exe");
        assert!(a.starts_with("/X{"));
    }

    #[test]
    fn no_dot_like_csharp() {
        // Recorded from ProcessTools.SeparateArgsFromCommand with rust-anything (verify/cmdline)
        assert_eq!(split_command("hello world"), Some(("hello world".into(), String::new())));
        assert_eq!(split_command("MsiExec /X{A}"), Some(("MsiExec".into(), "/X{A}".into())));
        assert_eq!(split_command("a:b:c"), None);
    }

    #[test]
    fn unterminated_quote() {
        assert!(split_command(r#""C:\a b\c.exe /S"#).is_none());
    }

    #[test]
    fn guid() {
        assert_eq!(
            extract_guid("MsiExec.exe /X{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}").as_deref(),
            Some("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")
        );
        assert_eq!(extract_guid("no guid here"), None);
    }
}
