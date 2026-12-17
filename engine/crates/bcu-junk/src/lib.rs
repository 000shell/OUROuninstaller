//! Leftover ("junk") finder, port of UninstallTools/Junk. Report only: nothing here deletes anything.
//! Ported scanners: InstallLocationScanner, UninstallerLocationScanner, CommonDriveJunkScanner,
//! UninstallerKeySearcher, SoftwareRegKeyScanner, PrefetchScanner, WerScanner, EventLogScanner,
//! FirewallRuleScanner, AppCompatFlagScanner, ShortcutJunk, plus Run-key startup entries.
//! Results are cleaned like JunkManager.CleanUpResults.

pub mod confidence;
mod extras;
pub mod lnk;
mod paths;
mod scanners;

use bcu_core::UninstallerEntry;
use confidence::{Confidence, Level};
use serde::Serialize;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub enum JunkKind {
    Directory,
    File,
    RegistryKey,
    RegistryValue,
}

#[derive(Debug, Clone, Serialize)]
pub struct JunkItem {
    pub kind: JunkKind,
    /// File system path, or registry key path
    pub path: String,
    /// Registry value name, for RegistryValue items
    pub value: Option<String>,
    pub scanner: &'static str,
    pub confidence: Confidence,
}

impl JunkItem {
    pub fn new(kind: JunkKind, path: impl Into<String>, scanner: &'static str) -> Self {
        JunkItem { kind, path: path.into(), value: None, scanner, confidence: Confidence::default() }
    }

    pub fn level(&self) -> Level {
        self.confidence.level()
    }

    /// Path plus value name, for display
    pub fn display(&self) -> String {
        match &self.value {
            Some(v) => format!("{} -> {v}", self.path),
            None => self.path.clone(),
        }
    }

    fn key(&self) -> String {
        format!("{}|{}", paths::normalize(&self.path).to_lowercase(), self.value.as_deref().unwrap_or("").to_lowercase())
    }
}

/// Finds leftovers of `target`. `all` is the full app list (used to avoid folders other apps still use).
pub fn find_junk(target: &UninstallerEntry, all: &[UninstallerEntry]) -> Vec<JunkItem> {
    let ctx = scanners::Context::new(all);
    let exes = target.sorted_executables.clone().unwrap_or_else(|| extras::executables(target));
    let mut results = Vec::new();
    // Same order as BCU runs its scanners, so merged duplicates keep the same "found by"
    results.extend(scanners::common_drive(&ctx, target));
    results.extend(scanners::install_location(&ctx, target));
    results.extend(scanners::uninstaller_location(&ctx, target));
    results.extend(scanners::uninstaller_key(&ctx, target));
    results.extend(scanners::software_regkey(&ctx, target));
    results.extend(extras::prefetch(&ctx, target, &exes));
    results.extend(extras::wer_reports(&exes));
    results.extend(extras::event_log(&ctx, target));
    results.extend(extras::firewall_rules(target));
    results.extend(extras::app_compat(target));
    results.extend(extras::startup_run_keys(target));
    results.extend(extras::shortcut_junk(&ctx, target));
    results.extend(extras::steam_temp(target));
    let mut cleaned = clean_up(results, &ctx);
    cleaned.sort_by(|a, b| b.confidence.raw().cmp(&a.confidence.raw()).then_with(|| a.path.cmp(&b.path)));
    cleaned
}

/// JunkManager.CleanUpResults: merge duplicates, drop known system folders and BCU-rs' own folder.
fn clean_up(input: Vec<JunkItem>, ctx: &scanners::Context) -> Vec<JunkItem> {
    let own_dir = std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|d| d.to_string_lossy().to_lowercase()));
    let mut out: Vec<JunkItem> = Vec::new();
    for item in input {
        let key = item.key();
        if let Some(first) = out.iter_mut().find(|x| x.key() == key) {
            first.confidence.add_range(item.confidence.0.iter().copied());
            continue;
        }
        if matches!(item.kind, JunkKind::Directory | JunkKind::File) {
            let p = paths::normalize(&item.path).to_lowercase();
            if ctx.prohibited.contains(&p) {
                continue;
            }
            if own_dir.as_deref().is_some_and(|d| p.starts_with(d)) {
                continue;
            }
        }
        out.push(item);
    }
    out
}
