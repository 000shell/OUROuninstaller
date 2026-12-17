//! C ABI used by the BCU WinForms fork (bcu-dark). Every function returns a UTF-8 JSON string
//! that the caller must release with `bcu_free`. Nothing here uninstalls or deletes anything.

use bcu_core::UninstallerEntry;
use std::ffi::{c_char, CStr, CString};
use std::panic::catch_unwind;

fn to_c(json: String) -> *mut c_char {
    // JSON never contains raw NUL bytes (serde_json escapes them)
    CString::new(json).map_or(std::ptr::null_mut(), CString::into_raw)
}

fn json_call(f: impl FnOnce() -> String + std::panic::UnwindSafe) -> *mut c_char {
    // A panic must not cross the FFI boundary: return null and let C# fall back to its own code
    catch_unwind(f).map_or(std::ptr::null_mut(), to_c)
}

/// Raw registry uninstallers, same as the C# RegistryFactory output (BCU's InfoAdders run afterwards in C#).
#[no_mangle]
pub extern "C" fn bcu_registry_json() -> *mut c_char {
    json_call(|| serde_json::to_string(&bcu_core::registry::registry_entries()).unwrap_or_default())
}

/// Steam library games + the Steam client.
#[no_mangle]
pub extern "C" fn bcu_steam_json() -> *mut c_char {
    json_call(|| serde_json::to_string(&bcu_core::steam::steam_entries()).unwrap_or_default())
}

/// Store (AppX/MSIX) apps of the current user.
#[no_mangle]
pub extern "C" fn bcu_store_json() -> *mut c_char {
    json_call(|| serde_json::to_string(&bcu_core::store::store_entries()).unwrap_or_default())
}

/// Component files of every MSI product: {"<product code>": [paths]}, existing paths only.
#[no_mangle]
pub extern "C" fn bcu_msi_files_json() -> *mut c_char {
    json_call(|| serde_json::to_string(&bcu_core::msi::product_files()).unwrap_or_default())
}

/// Leftovers of `target` (one entry as JSON); `all` is the JSON array of every listed app.
/// Report only: the caller decides what to do with the result.
///
/// # Safety
/// Both arguments must be valid NUL-terminated UTF-8 strings.
#[no_mangle]
pub unsafe extern "C" fn bcu_junk_json(target: *const c_char, all: *const c_char) -> *mut c_char {
    if target.is_null() || all.is_null() {
        return std::ptr::null_mut();
    }
    let (t, a) = unsafe { (CStr::from_ptr(target).to_string_lossy().into_owned(), CStr::from_ptr(all).to_string_lossy().into_owned()) };
    json_call(move || {
        let (Ok(t), Ok(a)) = (serde_json::from_str::<UninstallerEntry>(&t), serde_json::from_str::<Vec<UninstallerEntry>>(&a)) else {
            return String::new();
        };
        serde_json::to_string(&bcu_junk::find_junk(&t, &a)).unwrap_or_default()
    })
}

/// Frees a string returned by this library.
///
/// # Safety
/// `s` must come from one of the functions above and be freed only once.
#[no_mangle]
pub unsafe extern "C" fn bcu_free(s: *mut c_char) {
    if !s.is_null() {
        drop(unsafe { CString::from_raw(s) });
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn junk_roundtrip_and_bad_input() {
        let t = CString::new(r#"{"DisplayName":"Nonexistent App 123","InstallLocation":"C:\nope-123"}"#).unwrap();
        let all = CString::new("[]").unwrap();
        let bad = CString::new("not json").unwrap();
        unsafe {
            let r = bcu_junk_json(t.as_ptr(), all.as_ptr());
            assert!(!r.is_null());
            assert!(CStr::from_ptr(r).to_str().unwrap().starts_with('['));
            bcu_free(r);
            let r = bcu_junk_json(bad.as_ptr(), all.as_ptr());
            assert_eq!(CStr::from_ptr(r).to_str().unwrap(), "");
            bcu_free(r);
        }
    }
}
