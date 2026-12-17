// Port of StoreAppFactory + StoreAppHelper.QueryApps using WinRT PackageManager directly (no helper exe).
// shortcut: names come from Package.DisplayName instead of parsing AppxManifest + resources.pri, upgrade if names show ms-resource: strings.

use crate::entry::{UninstallerEntry, UninstallerKind};
use windows::core::HSTRING;
use windows::ApplicationModel::{Package, PackageSignatureKind};
use windows::Management::Deployment::{PackageManager, PackageTypes};

fn entry_from(p: &Package, windir: &str) -> windows::core::Result<Option<UninstallerEntry>> {
    let status = p.Status()?;
    if status.Disabled()? || status.NotAvailable()? {
        return Ok(None);
    }
    let id = p.Id()?;
    let full_name = id.FullName()?.to_string_lossy();
    let location = p.InstalledPath()?.to_string_lossy();
    if !std::path::Path::new(&location).join("AppxManifest.xml").is_file() {
        return Ok(None);
    }
    let name = p.DisplayName().map(|s| s.to_string_lossy()).unwrap_or_default();
    let name = if name.is_empty() || name.starts_with("ms-resource:") { id.Name()?.to_string_lossy() } else { name };
    let publisher = p.PublisherDisplayName().map(|s| s.to_string_lossy()).ok().filter(|s| !s.is_empty() && !s.starts_with("ms-resource:"));
    let is_protected = p.SignatureKind()? == PackageSignatureKind::System;
    let cmd = format!("powershell.exe -NoProfile -Command \"Remove-AppxPackage -Package '{full_name}'\"");
    let install_date = std::fs::metadata(&location)
        .and_then(|m| m.created())
        .ok()
        .map(|t| chrono::DateTime::<chrono::Local>::from(t).format("%Y-%m-%d").to_string());
    Ok(Some(UninstallerEntry {
        display_name: name,
        publisher,
        comment: Some(full_name.clone()),
        registry_key_name: Some(full_name),
        uninstall_string: Some(cmd.clone()),
        quiet_uninstall_string: Some(cmd),
        uninstaller_kind: UninstallerKind::StoreApp,
        system_component: is_protected || location.to_lowercase().starts_with(windir),
        install_location: Some(location),
        install_date,
        is_protected,
        is_valid: true,
        ..Default::default()
    }))
}

/// Store (AppX/MSIX) main packages of the current user.
pub fn store_entries() -> Vec<UninstallerEntry> {
    let windir = std::env::var("WINDIR").unwrap_or_else(|_| r"C:\Windows".into()).to_lowercase();
    let run = || -> windows::core::Result<Vec<UninstallerEntry>> {
        let pm = PackageManager::new()?;
        // Empty SID = current user
        let packages = pm.FindPackagesByUserSecurityIdWithPackageTypes(&HSTRING::new(), PackageTypes::Main)?;
        let mut out = Vec::new();
        for p in packages {
            if let Ok(Some(e)) = entry_from(&p, &windir) {
                out.push(e);
            }
        }
        Ok(out)
    };
    run().unwrap_or_default()
}
