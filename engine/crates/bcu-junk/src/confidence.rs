// Port of UninstallTools/Junk/Confidence/* and the name helpers they use
// (Sift4.SimplestDistance, StringTools.StripStringFromVersionNumber, ExtendedTrimEndAny, PublisherTrimmed).

use bcu_core::UninstallerEntry;
use serde::Serialize;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub struct Record {
    pub change: i32,
    pub reason: &'static str,
}

const fn rec(change: i32, reason: &'static str) -> Record {
    Record { change, reason }
}

pub const COMPANY_NAME_MATCH: Record = rec(4, "Company name matched");
pub const ALL_SUBDIRS_MATCHED: Record = rec(4, "All subdirectories matched");
pub const DIRECTORY_STILL_USED: Record = rec(-7, "Directory is still used by another application");
pub const EXPLICIT_CONNECTION: Record = rec(4, "Explicit connection to the application");
pub const ITEM_NAME_EQUALS_COMPANY_NAME: Record = rec(-2, "Item name equals company name");
pub const PRODUCT_NAME_DODGY_MATCH: Record = rec(-2, "Product name matched loosely");
pub const PRODUCT_NAME_PERFECT_MATCH: Record = rec(2, "Product name matched");
pub const QUESTIONABLE_DIRECTORY_NAME: Record = rec(-3, "Questionable directory name");
pub const IS_UNINSTALLER_REGISTRY_KEY: Record = rec(20, "Uninstaller registry key");
pub const IS_STORE_APP: Record = rec(-10, "Store app");
pub const USED_BY_SIMILAR_NAMED_APP: Record = rec(-2, "Used by an app with a similar name");
pub const DIRECTLY_INSIDE_KNOWN_FOLDER: Record = rec(-1, "Directly inside a known system folder");
/// Not in BCU: prefetch/report names that Windows itself also uses (e.g. timeout.exe) are not proof
pub const NAME_USED_BY_WINDOWS: Record = rec(-4, "A Windows program has the same file name");
/// Not in BCU: generic installer/updater names are shared by many apps
pub const GENERIC_FILE_NAME: Record = rec(-3, "Generic file name used by many apps");
pub const STEAM_TEMP_FOLDER: Record = rec(4, "Steam temporary folder of this game");
const LEVEL_BONUS: [&str; 3] = ["Item is at the top level", "Item is one level deep", "Item is two levels deep"];

#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Serialize)]
pub enum Level {
    Unknown,
    Bad,
    Questionable,
    Good,
    VeryGood,
}

#[derive(Debug, Clone, Default, Serialize)]
pub struct Confidence(pub Vec<Record>);

impl Confidence {
    pub fn add(&mut self, r: Record) {
        self.0.push(r);
    }

    /// Like ConfidenceCollection.AddRange: skips records already present
    pub fn add_range(&mut self, rs: impl IntoIterator<Item = Record>) {
        for r in rs {
            if !self.0.contains(&r) {
                self.0.push(r);
            }
        }
    }

    pub fn raw(&self) -> i32 {
        self.0.iter().map(|r| r.change).sum()
    }

    pub fn level(&self) -> Level {
        if self.0.is_empty() {
            return Level::Unknown;
        }
        match self.raw() {
            r if r < 0 => Level::Bad,
            r if r < 2 => Level::Questionable,
            r if r < 5 => Level::Good,
            _ => Level::VeryGood,
        }
    }
}

/// Sift4 "simplest" string distance, char-based like the C# original.
pub fn sift4(s1: &str, s2: &str, max_offset: usize) -> usize {
    let a: Vec<char> = s1.chars().collect();
    let b: Vec<char> = s2.chars().collect();
    let (l1, l2) = (a.len() as isize, b.len() as isize);
    if l1 == 0 {
        return l2 as usize;
    }
    if l2 == 0 {
        return l1 as usize;
    }
    let (mut c1, mut c2, mut lcss, mut local) = (0isize, 0isize, 0isize, 0isize);
    while c1 < l1 && c2 < l2 {
        if a[c1 as usize] == b[c2 as usize] {
            local += 1;
        } else {
            lcss += local;
            local = 0;
            if c1 != c2 {
                c1 = c1.max(c2);
                c2 = c1;
            }
            let mut i = 0isize;
            while (i as usize) < max_offset && c1 + i < l1 && c2 + i < l2 {
                if a[(c1 + i) as usize] == b[c2 as usize] {
                    c1 += i - 1;
                    c2 -= 1;
                    break;
                }
                if a[c1 as usize] == b[(c2 + i) as usize] {
                    c1 -= 1;
                    c2 += i - 1;
                    break;
                }
                i += 1;
            }
        }
        c1 += 1;
        c2 += 1;
    }
    lcss += local;
    (l1.max(l2) - lcss) as usize
}

fn ends_with_ci(s: &str, suffix: &str) -> bool {
    s.len() >= suffix.len()
        && s.is_char_boundary(s.len() - suffix.len())
        && s[s.len() - suffix.len()..].eq_ignore_ascii_case(suffix)
}

fn trim_punct(s: &str) -> &str {
    s.trim().trim_matches(|c| c == ',' || c == '.' || c == ' ')
}

/// StringTools.ExtendedTrimEndAny
pub fn trim_end_any(s: &str, trimmers: &[&str]) -> String {
    let mut r = trim_punct(s).to_string();
    'again: loop {
        for t in trimmers {
            if ends_with_ci(&r, t) {
                let cut = r.len() - t.len();
                if cut == 0 {
                    return String::new();
                }
                r = trim_punct(&r[..cut]).to_string();
                continue 'again;
            }
        }
        return r;
    }
}

/// StringTools.StripStringFromVersionNumber
pub fn strip_version(input: &str) -> String {
    let digits = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", ".", ",", "-", "_"];
    let mut s = input.to_string();
    loop {
        let prev = s.chars().count();
        s = s.trim().to_string();
        if s.is_empty() {
            return s;
        }
        if s.ends_with(')') {
            if let Some(b) = s.rfind('(') {
                if s[..b].chars().count() > 4 {
                    s = s[..b].trim_end().to_string();
                }
            }
        }
        s = trim_end_any(&s, &digits).trim_end().to_string();
        if ends_with_ci(&s, " v") {
            s.truncate(s.len() - 2);
        }
        s = trim_end_any(&s, &["Application", "Helper", " v", " CE"]).trim_end().to_string();
        if s.chars().count() == prev {
            return s;
        }
    }
}

pub fn display_name_trimmed(e: &UninstallerEntry) -> String {
    strip_version(&e.display_name)
}

pub fn publisher_trimmed(e: &UninstallerEntry) -> String {
    match e.publisher.as_deref().filter(|p| !p.is_empty()) {
        None => String::new(),
        Some(p) => trim_end_any(&p.replace("(R)", ""), &["corp", "corporation", "limited", "inc", "incorporated"]),
    }
}

/// ConfidenceGenerators.MatchStringToProductName: -1 = no match, 0-1 = close, 2+ = loose
pub fn match_to_product_name(e: &UninstallerEntry, item: &str) -> i32 {
    let product = display_name_trimmed(e).to_lowercase();
    let s = item.replace('_', " ").to_lowercase().trim().to_string();
    let lowest = product.chars().count().min(s.chars().count());
    if lowest <= 4 {
        return -1;
    }
    let result = sift4(&product, &s, 1);
    if result <= 1 {
        return result as i32;
    }
    let publisher = publisher_trimmed(e).to_lowercase();
    if publisher.chars().count() > 4 && product.contains(&publisher) {
        let trimmed = product.replace(&publisher, "").trim().to_string();
        if trimmed.chars().count() <= 4 {
            return -1;
        }
        let tr = sift4(&trimmed, &s, 1);
        if tr <= 1 {
            return tr as i32;
        }
    }
    if s.contains(&product) || product.contains(&s) {
        return 2;
    }
    if result < lowest / 3 {
        return result as i32;
    }
    -1
}

pub fn item_name_equals_company_name(e: &UninstallerEntry, item: &str) -> bool {
    let publisher = publisher_trimmed(e).to_lowercase();
    publisher != display_name_trimmed(e).to_lowercase() && publisher.contains(&item.to_lowercase())
}

fn last_component(path: &str) -> &str {
    path.trim_end_matches('\\').rsplit('\\').next().unwrap_or(path)
}

/// ConfidenceGenerators.GenerateConfidence
pub fn generate(item: &str, parent: &str, level: i32, e: &UninstallerEntry, is_known_folder: impl Fn(&str) -> bool) -> Vec<Record> {
    let m = match_to_product_name(e, item);
    let mut out = Vec::new();
    if m < 0 {
        return out;
    }
    out.push(if m < 2 { PRODUCT_NAME_PERFECT_MATCH } else { PRODUCT_NAME_DODGY_MATCH });
    let idx = (level.unsigned_abs() as usize).min(2);
    out.push(rec(2 - level.abs() * 2, LEVEL_BONUS[idx]));
    if item_name_equals_company_name(e, item) {
        out.push(ITEM_NAME_EQUALS_COMPANY_NAME);
    }
    if level > 0 {
        let parent_name = last_component(parent).replace('_', " ").to_lowercase();
        if publisher_trimmed(e).to_lowercase().contains(&parent_name) {
            out.push(COMPANY_NAME_MATCH);
        }
    }
    if is_known_folder(parent) {
        out.push(DIRECTLY_INSIDE_KNOWN_FOLDER);
    }
    out
}

/// ConfidenceGenerators.TestForSimilarNames: returns indexes (into `created`) that get UsedBySimilarNamedApp.
/// `created` holds the item names. Containment is case-sensitive, like the C# code.
pub fn similar_name_hits(this: &UninstallerEntry, all: &[UninstallerEntry], created: &[String]) -> Vec<usize> {
    if created.is_empty() {
        return Vec::new();
    }
    let this_name = display_name_trimmed(this);
    let others: Vec<String> = all
        .iter()
        .filter(|x| !std::ptr::eq(*x, this))
        .map(display_name_trimmed)
        .filter(|n| !n.contains(&this_name))
        .collect();
    let mut hits: Vec<usize> = (0..created.len())
        .filter(|&i| others.iter().any(|o| o.contains(&created[i])))
        .collect();
    if created.len() >= 2 {
        let mut related: Vec<usize> = (0..created.len())
            .filter(|&i| created[i].contains(&this_name) || this_name.contains(&created[i]))
            .collect();
        related.sort_by_key(|&i| sift4(&created[i], &this_name, 100));
        for i in related.into_iter().skip(1) {
            if !hits.contains(&i) {
                hits.push(i);
            }
        }
    }
    hits
}

#[cfg(test)]
mod tests {
    use super::*;

    fn app(name: &str, publisher: &str) -> UninstallerEntry {
        UninstallerEntry { display_name: name.into(), publisher: Some(publisher.into()), ..Default::default() }
    }

    #[test]
    fn sift() {
        assert_eq!(sift4("notepad++", "notepad++", 1), 0);
        assert_eq!(sift4("", "abc", 1), 3);
        assert!(sift4("discord", "dlscord", 1) <= 1);
    }

    #[test]
    fn strip() {
        assert_eq!(strip_version("7-Zip 26.06 (x64)"), "7-Zip");
        assert_eq!(strip_version("Git version 2.56.1"), "Git version");
        assert_eq!(strip_version("Inno Setup version 6.7.4"), "Inno Setup version");
        assert_eq!(strip_version("OBS Studio"), "OBS Studio");
    }

    #[test]
    fn publisher() {
        assert_eq!(publisher_trimmed(&app("x", "Valve Corporation")), "Valve");
        assert_eq!(publisher_trimmed(&app("x", "GitHub, Inc.")), "GitHub");
    }

    #[test]
    fn matching() {
        let obs = app("OBS Studio", "OBS Project");
        assert_eq!(match_to_product_name(&obs, "obs-studio"), 1); // one char differs ("-" vs " ")
        assert_eq!(match_to_product_name(&obs, "OBS_Studio"), 0); // "_" counts as space
        assert_eq!(match_to_product_name(&obs, "Steam"), -1);
        assert_eq!(match_to_product_name(&obs, "obs"), -1); // too short
        let chrome = app("Google Chrome", "Google LLC");
        assert!(match_to_product_name(&chrome, "Chrome") >= 0);
    }

    #[test]
    fn levels() {
        let mut c = Confidence::default();
        assert_eq!(c.level(), Level::Unknown);
        c.add(EXPLICIT_CONNECTION);
        assert_eq!(c.level(), Level::Good);
        c.add(DIRECTORY_STILL_USED);
        assert_eq!(c.level(), Level::Bad);
        c.add_range([EXPLICIT_CONNECTION]);
        assert_eq!(c.0.len(), 2);
    }
}
