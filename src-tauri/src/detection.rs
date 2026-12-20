use std::{
    ffi::OsString,
    os::windows::ffi::OsStringExt,
    path::{Path, PathBuf},
};
use windows_sys::Win32::{
    Storage::FileSystem::{GetDriveTypeW, GetLogicalDrives},
    System::{
        Registry::{RegGetValueW, HKEY_CURRENT_USER, RRF_RT_REG_SZ},
        WindowsProgramming::DRIVE_FIXED,
    },
};

const GAME: &str = "GenshinImpact.exe";

pub fn valid(path: &Path) -> bool {
    path.is_absolute()
        && path
            .file_name()
            .is_some_and(|s| s.eq_ignore_ascii_case(GAME))
        && path.is_file()
        && path.with_file_name("GenshinImpact_Data").is_dir()
}

fn registry_path(key: &str, name: &str) -> Option<PathBuf> {
    let key: Vec<_> = key.encode_utf16().chain([0]).collect();
    let name: Vec<_> = name.encode_utf16().chain([0]).collect();
    let mut data = vec![0u16; 32768];
    let mut bytes = (data.len() * 2) as u32;
    let status = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            key.as_ptr(),
            name.as_ptr(),
            RRF_RT_REG_SZ,
            std::ptr::null_mut(),
            data.as_mut_ptr().cast(),
            &mut bytes,
        )
    };
    if status != 0 || bytes <= 2 {
        return None;
    }
    let path = PathBuf::from(OsString::from_wide(&data[..bytes as usize / 2 - 1]));
    path.is_absolute().then_some(path)
}

pub fn find_in(root: &Path) -> Option<PathBuf> {
    for suffix in [
        "",
        "Genshin Impact game",
        r"games\Genshin Impact game",
        r"HoYoPlay\games\Genshin Impact game",
        r"Genshin Impact\Genshin Impact game",
        r"Epic Games\GenshinImpact\Genshin Impact game",
        r"GenshinImpact\Genshin Impact game",
    ] {
        let path = root.join(suffix).join(GAME);
        if valid(&path) {
            return Some(path);
        }
    }
    None
}

pub fn detect(base: &Path) -> Option<PathBuf> {
    for (key, name) in [
        (
            r"Software\Cognosphere\HYP\1_0\hk4e_global",
            "GameInstallPath",
        ),
        (r"Software\Cognosphere\HYP\1_0", "InstallPath"),
        (r"Software\miHoYo\Genshin Impact", "InstallPath"),
    ] {
        if let Some(path) = registry_path(key, name).and_then(|dir| find_in(&dir)) {
            return Some(path);
        }
    }
    if let Some(path) = find_in(base) {
        return Some(path);
    }
    let mask = unsafe { GetLogicalDrives() };
    for index in 2..26 {
        if mask & (1 << index) == 0 {
            continue;
        }
        let drive = (b'A' + index) as char;
        let root = [drive as u16, 58, 92, 0];
        if unsafe { GetDriveTypeW(root.as_ptr()) } != DRIVE_FIXED {
            continue;
        }
        let root = PathBuf::from(format!(r"{drive}:\"));
        for dir in ["", "Games", "Program Files", "Program Files (x86)"] {
            if let Some(path) = find_in(&root.join(dir)) {
                return Some(path);
            }
        }
    }
    None
}
