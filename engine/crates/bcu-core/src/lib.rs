//! Core of the BCU Rust port: uninstaller entry model and data sources.
pub mod cmdline;
pub mod enrich;
pub mod entry;
pub mod kind;
pub mod msi;
pub mod registry;
pub mod steam;
pub mod store;

pub use entry::{MachineType, UninstallerEntry, UninstallerKind};

/// Registry entries with BCU's InfoAdders applied (no Steam/Store).
pub fn registry_list() -> Vec<UninstallerEntry> {
    let installed = registry::msi_products();
    let (mut list, products) = rayon::join(|| registry::registry_entries_with(&installed), msi::load_products);
    enrich::enrich(&mut list, &installed, &products);
    list
}

/// Full list: registry entries with BCU's InfoAdders applied, Steam library games, Store apps.
pub fn list_all() -> Vec<UninstallerEntry> {
    let (mut list, store) = rayon::join(registry_list, store::store_entries);
    steam::merge_steam(&mut list);
    list.extend(store);
    list
}
