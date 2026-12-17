// Port of UninstallTools/ApplicationUninstallerEntry.cs (subset).
// Field names serialize in PascalCase to match BCU-console's JSON export, so lists can be diffed.

use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Serialize, Deserialize, Default)]
pub enum UninstallerKind {
    #[default]
    Unknown,
    Msiexec,
    InnoSetup,
    Steam,
    Nsis,
    InstallShield,
    SdbInst,
    WindowsFeature,
    WindowsUpdate,
    StoreApp,
    SimpleDelete,
    Chocolatey,
    Oculus,
    PowerShell,
    Scoop,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize, Default)]
pub enum MachineType {
    #[default]
    Unknown,
    X86,
    X64,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct UninstallerEntry {
    pub display_name: String,
    pub display_version: Option<String>,
    pub publisher: Option<String>,
    pub comment: Option<String>,
    pub about_url: Option<String>,
    pub install_location: Option<String>,
    pub install_source: Option<String>,
    /// YYYY-MM-DD
    pub install_date: Option<String>,
    pub estimated_size_kb: u64,
    pub uninstall_string: Option<String>,
    pub quiet_uninstall_string: Option<String>,
    pub uninstaller_kind: UninstallerKind,
    pub uninstaller_location: Option<String>,
    #[serde(rename = "Is64Bit")]
    pub is_64_bit: MachineType,
    pub is_protected: bool,
    pub is_registered: bool,
    pub is_orphaned: bool,
    pub is_update: bool,
    pub is_valid: bool,
    pub system_component: bool,
    pub registry_key_name: Option<String>,
    pub registry_path: Option<String>,
    pub parent_key_name: Option<String>,
    pub bundle_provider_key: Option<String>,
    pub display_icon: Option<String>,
    pub modify_path: Option<String>,
    /// Executables of the app, best first. Only set by the BCU C# bridge (its InfoAdders compute it);
    /// when None the junk scanners look for exes in the install folder themselves.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub sorted_executables: Option<Vec<String>>,
}

impl UninstallerEntry {
    pub fn uninstall_possible(&self) -> bool {
        self.uninstall_string.as_deref().is_some_and(|s| !s.trim().is_empty())
    }

    pub fn quiet_uninstall_possible(&self) -> bool {
        self.quiet_uninstall_string.as_deref().is_some_and(|s| !s.trim().is_empty())
    }
}
