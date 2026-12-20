use crate::store::{self, Result, Settings};
use serde_json::{json, Value};
use std::{
    os::windows::ffi::OsStrExt,
    path::Path,
    process::{Child, Command},
    sync::atomic::{AtomicBool, Ordering},
    time::Duration,
};
use windows_sys::Win32::{
    Foundation::{CloseHandle, INVALID_HANDLE_VALUE},
    System::{
        Diagnostics::ToolHelp::{
            CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W,
            TH32CS_SNAPPROCESS,
        },
        SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX},
        Threading::{
            OpenProcess, QueryFullProcessImageNameW, TerminateProcess,
            PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_TERMINATE,
        },
    },
    UI::{
        Input::KeyboardAndMouse::{
            GetAsyncKeyState, SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, INPUT_MOUSE, KEYBDINPUT,
            KEYEVENTF_KEYUP, MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP, MOUSEEVENTF_MIDDLEDOWN,
            MOUSEEVENTF_MIDDLEUP, MOUSEEVENTF_MOVE, MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP,
            MOUSEEVENTF_WHEEL, MOUSEEVENTF_XDOWN, MOUSEEVENTF_XUP, MOUSEINPUT,
        },
        Shell::ShellExecuteW,
        WindowsAndMessaging::{GetForegroundWindow, GetWindowThreadProcessId},
    },
};

pub fn running(path: &str) -> Vec<u32> {
    if path.is_empty() {
        return vec![];
    }
    let Some(name) = Path::new(path).file_name().and_then(|name| name.to_str()) else {
        return vec![];
    };
    let mut result = Vec::new();
    unsafe {
        let snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if snap == INVALID_HANDLE_VALUE {
            return result;
        }
        let mut entry: PROCESSENTRY32W = std::mem::zeroed();
        entry.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
        let mut ok = Process32FirstW(snap, &mut entry);
        while ok != 0 {
            let len = entry
                .szExeFile
                .iter()
                .position(|&c| c == 0)
                .unwrap_or(entry.szExeFile.len());
            if String::from_utf16_lossy(&entry.szExeFile[..len]).eq_ignore_ascii_case(name) {
                let handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, entry.th32ProcessID);
                if !handle.is_null() {
                    let mut buffer = vec![0u16; 32768];
                    let mut size = buffer.len() as u32;
                    if QueryFullProcessImageNameW(handle, 0, buffer.as_mut_ptr(), &mut size) != 0 {
                        let full = String::from_utf16_lossy(&buffer[..size as usize]);
                        if full.eq_ignore_ascii_case(path)
                            || match (
                                Path::new(&full).canonicalize(),
                                Path::new(path).canonicalize(),
                            ) {
                                (Ok(a), Ok(b)) => a == b,
                                _ => false,
                            }
                        {
                            result.push(entry.th32ProcessID);
                        }
                    }
                    CloseHandle(handle);
                }
            }
            ok = Process32NextW(snap, &mut entry);
        }
        CloseHandle(snap);
    }
    result
}

pub fn spawn(path: &str, args: &[String]) -> Result<Child> {
    let path = Path::new(path);
    if !path.is_file() {
        return Err(format!("Không tìm thấy {}", path.display()));
    }
    let mut command = Command::new(path);
    if let Some(parent) = path.parent() {
        command.current_dir(parent);
    }
    command.args(args).spawn().map_err(store::err)
}

pub fn legacy_launcher_running() -> bool {
    unsafe {
        let snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if snap == INVALID_HANDLE_VALUE {
            return false;
        }
        let mut entry: PROCESSENTRY32W = std::mem::zeroed();
        entry.dwSize = std::mem::size_of::<PROCESSENTRY32W>() as u32;
        let mut ok = Process32FirstW(snap, &mut entry);
        let mut found = false;
        while ok != 0 {
            let len = entry
                .szExeFile
                .iter()
                .position(|&c| c == 0)
                .unwrap_or(entry.szExeFile.len());
            if String::from_utf16_lossy(&entry.szExeFile[..len])
                .eq_ignore_ascii_case("HoYoLauncher.exe")
            {
                found = true;
                break;
            }
            ok = Process32NextW(snap, &mut entry);
        }
        CloseHandle(snap);
        found
    }
}

pub fn parse_resolution(spec: &str) -> Option<(u32, u32)> {
    let trimmed = spec.trim();
    if trimmed.is_empty() {
        return None;
    }
    let (w, h) = trimmed.split_once(['x', 'X', '×'])?;
    let w = w.trim().parse::<u32>().ok()?;
    let h = h.trim().parse::<u32>().ok()?;
    if (640..=7680).contains(&w) && (480..=4320).contains(&h) {
        Some((w, h))
    } else {
        None
    }
}

pub fn game_launch_args(settings: &Settings) -> Vec<String> {
    let mut args = Vec::new();
    match settings.game_display_mode.as_str() {
        "windowed" => {
            args.push("-screen-fullscreen".into());
            args.push("0".into());
        }
        "fullscreen" => {
            args.push("-screen-fullscreen".into());
            args.push("1".into());
        }
        "borderless" => {
            args.push("-popupwindow".into());
            args.push("-screen-fullscreen".into());
            args.push("0".into());
        }
        _ => {}
    }
    if let Some((w, h)) = parse_resolution(&settings.game_resolution) {
        args.push("-screen-width".into());
        args.push(w.to_string());
        args.push("-screen-height".into());
        args.push(h.to_string());
    }
    args
}

// Let Windows show its normal UAC prompt only when the selected program requires it.
fn start_program(exe: &str, args: &[String]) -> Result<()> {
    let path = Path::new(exe);
    let dir = path.parent().ok_or("Đường dẫn khởi chạy không hợp lệ")?;
    match Command::new(path).args(args).current_dir(dir).spawn() {
        Ok(_) => return Ok(()),
        Err(e) if e.raw_os_error() == Some(740) => {}
        Err(e) => return Err(format!("Không thể chạy {exe}. {e}")),
    }
    let wide_path = |p: &Path| p.as_os_str().encode_wide().chain([0]).collect::<Vec<_>>();
    let wide_params = if args.is_empty() {
        None
    } else {
        Some(args.join(" ").encode_utf16().chain([0]).collect::<Vec<_>>())
    };
    let result = unsafe {
        ShellExecuteW(
            std::ptr::null_mut(),
            std::ptr::null(),
            wide_path(path).as_ptr(),
            wide_params
                .as_ref()
                .map_or(std::ptr::null(), |v| v.as_ptr()),
            wide_path(dir).as_ptr(),
            1,
        )
    };
    if result as isize <= 32 {
        return Err(format!("Windows chưa cho phép khởi chạy {exe}"));
    }
    Ok(())
}

pub async fn launch(settings: Settings) -> Result<()> {
    if !crate::detection::valid(Path::new(&settings.game_exe)) {
        return Err("Chưa chọn file game hợp lệ".into());
    }
    if !Path::new(&settings.loader_exe).is_file() {
        return Err("Chưa chọn 3DMigoto Loader.exe".into());
    }
    if !running(&settings.game_exe).is_empty() {
        return Ok(());
    }
    if running(&settings.loader_exe).is_empty() {
        start_program(&settings.loader_exe, &[])?;
        let mut ready = false;
        for _ in 0..60 {
            if !running(&settings.loader_exe).is_empty() {
                ready = true;
                break;
            }
            tokio::time::sleep(Duration::from_secs(1)).await;
        }
        if !ready {
            return Err("3DMigoto Loader không sẵn sàng sau 60 giây".into());
        }
    }
    tokio::time::sleep(Duration::from_millis(
        settings.launch_delay.clamp(1000, 5000),
    ))
    .await;
    if running(&settings.loader_exe).is_empty() {
        return Err(
            "3DMigoto đã thoát trước khi game khởi chạy. Kiểm tra d3dx.ini và quyền chạy loader."
                .into(),
        );
    }
    if running(&settings.game_exe).is_empty() {
        let args = game_launch_args(&settings);
        start_program(&settings.game_exe, &args)?;
    }
    Ok(())
}

pub fn stop(path: &str) -> Result<()> {
    for pid in running(path) {
        unsafe {
            let handle = OpenProcess(PROCESS_TERMINATE, 0, pid);
            if handle.is_null() {
                return Err("Không có quyền kết thúc tiến trình game".into());
            }
            let ok = TerminateProcess(handle, 0);
            CloseHandle(handle);
            if ok == 0 {
                return Err("Không thể kết thúc game".into());
            }
        }
    }
    Ok(())
}

fn foreground_game(path: &str) -> bool {
    let mut pid = 0;
    unsafe {
        GetWindowThreadProcessId(GetForegroundWindow(), &mut pid);
    }
    running(path).contains(&pid)
}

fn key(vk: u16, up: bool) {
    let input = INPUT {
        r#type: INPUT_KEYBOARD,
        Anonymous: INPUT_0 {
            ki: KEYBDINPUT {
                wVk: vk,
                wScan: 0,
                dwFlags: if up { KEYEVENTF_KEYUP } else { 0 },
                time: 0,
                dwExtraInfo: 0,
            },
        },
    };
    unsafe {
        SendInput(1, &input, std::mem::size_of::<INPUT>() as i32);
    }
}

fn mouse(flags: u32, dx: i32, dy: i32, data: u32) {
    let input = INPUT {
        r#type: INPUT_MOUSE,
        Anonymous: INPUT_0 {
            mi: MOUSEINPUT {
                dx,
                dy,
                mouseData: data,
                dwFlags: flags,
                time: 0,
                dwExtraInfo: 0,
            },
        },
    };
    unsafe {
        SendInput(1, &input, std::mem::size_of::<INPUT>() as i32);
    }
}

fn button(button: i64, up: bool) -> (u32, u32) {
    match (button, up) {
        (0, false) => (MOUSEEVENTF_LEFTDOWN, 0),
        (0, true) => (MOUSEEVENTF_LEFTUP, 0),
        (1, false) => (MOUSEEVENTF_RIGHTDOWN, 0),
        (1, true) => (MOUSEEVENTF_RIGHTUP, 0),
        (2, false) => (MOUSEEVENTF_MIDDLEDOWN, 0),
        (2, true) => (MOUSEEVENTF_MIDDLEUP, 0),
        (3 | 4, false) => (MOUSEEVENTF_XDOWN, (button - 2) as u32),
        (3 | 4, true) => (MOUSEEVENTF_XUP, (button - 2) as u32),
        _ => (0, 0),
    }
}

fn panic_pressed() -> bool {
    unsafe {
        if GetAsyncKeyState(0x13) < 0 {
            return true;
        }
        GetAsyncKeyState(0x11) < 0
            && GetAsyncKeyState(0x12) < 0
            && GetAsyncKeyState(0x10) < 0
            && GetAsyncKeyState(0x7B) < 0
    }
}

pub async fn play_macro(data: Value, game: String, cancel: &AtomicBool) -> Result<()> {
    let steps = data["steps"].as_array().ok_or("Macro chưa có thao tác")?;
    if steps.is_empty() {
        return Err("Macro chưa có thao tác".into());
    }
    let restrict = data["restrictToGame"].as_bool().unwrap_or(true);
    if restrict && !foreground_game(&game) {
        return Err("Hãy chuyển cửa sổ game lên trước khi phát macro".into());
    }
    let repeats = if data["stopMode"] == 2 {
        data["repeatCount"].as_u64().unwrap_or(1).clamp(1, 1000)
    } else {
        1
    };
    let jmin = data["jitterMinMs"].as_u64().unwrap_or(0).min(5000);
    let jmax = data["jitterMaxMs"]
        .as_u64()
        .unwrap_or(0)
        .min(5000)
        .max(jmin);
    let mut rng_state = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_nanos() as u64)
        .unwrap_or(0x9e3779b97f4a7c15)
        | 1;
    let mut next_jitter = || -> u64 {
        if jmax == 0 {
            return 0;
        }
        rng_state ^= rng_state << 13;
        rng_state ^= rng_state >> 7;
        rng_state ^= rng_state << 17;
        jmin + (rng_state % (jmax - jmin + 1))
    };
    let mut held = Vec::new();
    let mut buttons = Vec::new();
    'play: for _ in 0..repeats {
        for step in steps {
            let mut wait = step["delayMs"]
                .as_u64()
                .unwrap_or(0)
                .saturating_add(next_jitter())
                .min(60000);
            while wait > 0 {
                if cancel.load(Ordering::SeqCst) || panic_pressed() {
                    break 'play;
                }
                let duration = wait.min(20);
                tokio::time::sleep(Duration::from_millis(duration)).await;
                wait -= duration;
            }
            if cancel.load(Ordering::SeqCst)
                || (restrict && !foreground_game(&game))
                || panic_pressed()
            {
                break 'play;
            }
            let vk = step["vk"].as_u64().unwrap_or(0).min(255) as u16;
            match step["kind"].as_u64().unwrap_or(99) {
                0 if vk > 0 => {
                    key(vk, false);
                    if !held.contains(&vk) {
                        held.push(vk);
                    }
                }
                1 if vk > 0 => {
                    key(vk, true);
                    held.retain(|v| *v != vk);
                }
                2 => mouse(
                    MOUSEEVENTF_MOVE,
                    step["dx"].as_i64().unwrap_or(0) as i32,
                    step["dy"].as_i64().unwrap_or(0) as i32,
                    0,
                ),
                3 | 4 => {
                    let b = step["button"].as_i64().unwrap_or(0);
                    let up = step["kind"] == 4;
                    let (flag, d) = button(b, up);
                    if flag != 0 {
                        mouse(flag, 0, 0, d);
                    }
                    if up {
                        buttons.retain(|v| *v != b);
                    } else if !buttons.contains(&b) {
                        buttons.push(b);
                    }
                }
                5 => mouse(
                    MOUSEEVENTF_WHEEL,
                    0,
                    0,
                    step["wheel"].as_i64().unwrap_or(0) as u32,
                ),
                _ => {}
            }
        }
    }
    for vk in held {
        key(vk, true);
    }
    for b in buttons {
        let (flag, data) = button(b, true);
        mouse(flag, 0, 0, data);
    }
    Ok(())
}

pub fn memory() -> Value {
    unsafe {
        let mut info: MEMORYSTATUSEX = std::mem::zeroed();
        info.dwLength = std::mem::size_of::<MEMORYSTATUSEX>() as u32;
        if GlobalMemoryStatusEx(&mut info) != 0 {
            return json!({"total": info.ullTotalPhys,"available": info.ullAvailPhys,"load":info.dwMemoryLoad});
        }
    }
    json!({"total":0,"available":0,"load":0})
}
