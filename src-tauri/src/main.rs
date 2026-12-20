#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod detection;
mod fix;
mod game;
mod gi_fix;
mod mods;
mod portable;
mod store;
mod story;
#[cfg(test)]
mod tests;
mod tools;

use serde_json::{json, Value};
use std::{
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicBool, AtomicU32, Ordering},
        Mutex,
    },
    time::Duration,
};
use store::{Result, Settings, Store};
use tauri::{
    menu::{Menu, MenuItem},
    tray::{MouseButton, MouseButtonState, TrayIconBuilder, TrayIconEvent},
    Manager, State, WindowEvent,
};

fn exe_dir() -> Result<PathBuf> {
    std::env::current_exe()
        .map_err(store::err)?
        .parent()
        .map(Path::to_owned)
        .ok_or_else(|| "Không xác định được thư mục launcher".into())
}

#[tauri::command]
async fn detect_game() -> Result<PathBuf> {
    detection::detect(&exe_dir()?).ok_or_else(|| {
        "Chưa tìm thấy game. Hãy chọn GenshinImpact.exe trong thư mục có GenshinImpact_Data.".into()
    })
}

#[tauri::command]
async fn bundled_loader(state: State<'_, AppState>) -> Result<Settings> {
    let root = state.lock()?.root().to_owned();
    portable::install(&root)?;
    let mut settings = Settings::default();
    portable::use_bundled(&mut settings, &root);
    Ok(settings)
}

struct AppState {
    store: Mutex<Store>,
    launching: AtomicBool,
    macro_running: AtomicBool,
    cancel_macro: AtomicBool,
    story_running: AtomicBool,
    cancel_story: AtomicBool,
    story_clicks: AtomicU32,
}
impl AppState {
    fn lock(&self) -> Result<std::sync::MutexGuard<'_, Store>> {
        self.store.lock().map_err(store::err)
    }
}

#[tauri::command]
fn snapshot(state: State<AppState>) -> Result<Value> {
    let mut store = state.lock()?;
    mods::reconcile(&mut store.db);
    Ok(store.snapshot())
}

#[tauri::command]
fn open_database(state: State<AppState>, path: String) -> Result<Value> {
    let mut store = state.lock()?;
    store.load(PathBuf::from(path))?;
    store.startup_warning = None;
    portable::configure(&mut store, &exe_dir()?)?;
    mods::reconcile(&mut store.db);
    Ok(store.snapshot())
}

#[tauri::command]
fn save_settings(state: State<AppState>, mut settings: Settings) -> Result<Value> {
    let mut store = state.lock()?;
    if !settings.game_exe.is_empty() && !detection::valid(Path::new(&settings.game_exe)) {
        return Err("Chọn GenshinImpact.exe trong thư mục có GenshinImpact_Data".into());
    }
    for (path, label, dir) in [
        (&settings.loader_exe, "Loader", false),
        (&settings.mods_path, "Mods", true),
    ] {
        if !path.is_empty()
            && !(if dir {
                Path::new(path).is_dir()
            } else {
                Path::new(path).is_file()
            })
        {
            return Err(format!("Đường dẫn {label} không hợp lệ"));
        }
    }
    settings.launch_delay = settings.launch_delay.clamp(1000, 5000);
    settings.background_opacity = settings.background_opacity.clamp(0.2, 1.0);
    if !settings.game_resolution.trim().is_empty()
        && game::parse_resolution(&settings.game_resolution).is_none()
    {
        return Err("Kích thước màn hình game không hợp lệ (ví dụ: 1920x1080)".into());
    }
    if !matches!(
        settings.game_display_mode.as_str(),
        "default" | "windowed" | "fullscreen" | "borderless"
    ) {
        settings.game_display_mode = "default".into();
    }
    if settings.library_layout != "grid" {
        settings.library_layout = "list".into();
    }
    if store.file.is_none() {
        portable::sync_target(store.root(), &settings)?;
        store.create(settings)?;
    } else {
        if !settings
            .data_path
            .eq_ignore_ascii_case(&store.db.settings.data_path)
        {
            return Err("Để thay kho Data Mods, hãy mở datalauncher.json của kho mới".into());
        }
        let old = store.db.settings.clone();
        portable::sync_target(store.root(), &settings)?;
        store.db.settings = Settings {
            extra: old.extra.clone(),
            ..settings
        };
        if let Err(e) = store.save() {
            store.db.settings = old;
            return Err(e);
        }
    }
    mods::reconcile(&mut store.db);
    Ok(store.snapshot())
}

#[tauri::command]
fn save_ui_prefs(state: State<AppState>, prefs: Value) -> Result<Value> {
    let mut store = state.lock()?;
    if store.file.is_none() {
        return Ok(store.snapshot());
    }
    let old = store.db.settings.clone();
    let s = &mut store.db.settings;
    if let Some(v) = prefs["theme"].as_str() {
        s.theme = if v == "light" { "light" } else { "dark" }.into();
    }
    if let Some(v) = prefs["gameResolution"].as_str() {
        if v.trim().is_empty() {
            s.game_resolution.clear();
        } else if let Some((w, h)) = game::parse_resolution(v) {
            s.game_resolution = format!("{w}x{h}");
        }
    }
    if let Some(v) = prefs["gameDisplayMode"].as_str() {
        s.game_display_mode = match v {
            "windowed" | "fullscreen" | "borderless" => v,
            _ => "default",
        }
        .into();
    }
    if let Some(v) = prefs["heroImage"].as_str() {
        s.hero_image = v.to_owned();
    }
    if let Some(v) = prefs["backgroundImage"].as_str() {
        s.background_image = v.to_owned();
    }
    if let Some(v) = prefs["backgroundOpacity"].as_f64() {
        s.background_opacity = v.clamp(0.2, 1.0);
    }
    if let Some(v) = prefs["libraryLayout"].as_str() {
        s.library_layout = if v == "grid" { "grid" } else { "list" }.into();
    }
    if let Some(v) = prefs["sidebarCollapsed"].as_bool() {
        s.sidebar_collapsed = v;
    }
    if let Some(v) = prefs["faceFix"].as_bool() {
        s.face_fix = v;
    }
    if let Some(v) = prefs["starluxeDir"].as_str() {
        s.starluxe_dir = v.to_owned();
    }
    if let Some(v) = prefs["starluxeIni"].as_str() {
        s.starluxe_ini = v.to_owned();
    }
    if let Some(v) = prefs["storyInterval"].as_u64() {
        s.story_interval = v.clamp(100, 2000);
    }
    if let Some(v) = prefs["storyThreshold"].as_f64() {
        s.story_threshold = v.clamp(0.82, 0.95);
    }
    if let Some(v) = prefs["storyFirst"].as_bool() {
        s.story_first = v;
    }
    if let Some(v) = prefs["petExe"].as_str() {
        s.pet_exe = v.to_owned();
    }
    if let Some(v) = prefs["petModel"].as_str() {
        s.pet_model = v.to_owned();
    }
    if let Some(v) = prefs["petScale"].as_f64() {
        s.pet_scale = v.clamp(0.25, 2.0);
    }
    if let Some(v) = prefs["petClickThrough"].as_bool() {
        s.pet_click_through = v;
    }
    if let Some(v) = prefs["minimizeToTray"].as_bool() {
        s.minimize_to_tray = v;
    }
    if let Some(v) = prefs["closeToTray"].as_bool() {
        s.close_to_tray = v;
    }
    if let Err(e) = store.save() {
        store.db.settings = old;
        return Err(e);
    }
    Ok(store.snapshot())
}

#[tauri::command]
fn add_entity(state: State<AppState>, category: String, name: String) -> Result<Value> {
    let name = store::safe_name(&name)?;
    let mut store = state.lock()?;
    if store.file.is_none() {
        return Err("Hãy thiết lập kho dữ liệu".into());
    }
    let old = store.db.clone();
    store.db.groups_mut(&category)?.entry(name).or_default();
    if let Err(e) = store.save() {
        store.db = old;
        return Err(e);
    }
    Ok(store.snapshot())
}

#[tauri::command]
async fn import_mods(
    state: State<'_, AppState>,
    sources: Vec<String>,
    category: String,
    entity: String,
) -> Result<Value> {
    let mut store = state.lock()?;
    let mut imported = Vec::new();
    let mut errors = Vec::new();
    for source in sources {
        match mods::import(&mut store, Path::new(&source), &category, &entity) {
            Ok(name) => imported.push(name),
            Err(e) => errors.push(format!("{source}: {e}")),
        }
    }
    Ok(json!({"snapshot":store.snapshot(),"imported":imported,"errors":errors}))
}

#[tauri::command]
fn toggle_mod(state: State<AppState>, id: String, enabled: bool) -> Result<Value> {
    let mut s = state.lock()?;
    mods::toggle(&mut s, &id, enabled)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn pin_mod(state: State<AppState>, id: String, pinned: bool) -> Result<Value> {
    let mut s = state.lock()?;
    let item = s.db.find(&id)?;
    let old = s.db.clone();
    s.db.find_mut(&item)?.pinned = pinned;
    if let Err(e) = s.save() {
        s.db = old;
        return Err(e);
    }
    Ok(s.snapshot())
}

#[tauri::command]
fn trash_mod(state: State<AppState>, id: String) -> Result<Value> {
    let mut s = state.lock()?;
    mods::trash(&mut s, &id)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn restore_mod(state: State<AppState>, id: String) -> Result<Value> {
    let mut s = state.lock()?;
    mods::restore(&mut s, &id)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn delete_trash(state: State<AppState>, id: String) -> Result<Value> {
    let mut s = state.lock()?;
    mods::delete_trash(&mut s, &id)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn empty_trash(state: State<AppState>) -> Result<Value> {
    let mut s = state.lock()?;
    let count = mods::empty_trash(&mut s)?;
    Ok(json!({"snapshot": s.snapshot(), "count": count}))
}

#[tauri::command]
fn sync_library(state: State<AppState>) -> Result<Value> {
    let mut s = state.lock()?;
    let added = mods::sync_library(&mut s)?;
    Ok(json!({"snapshot": s.snapshot(), "added": added}))
}

#[tauri::command]
fn update_mod(
    state: State<AppState>,
    id: String,
    name: String,
    category: String,
    entity: String,
) -> Result<Value> {
    let mut s = state.lock()?;
    mods::update_mod(&mut s, &id, &name, &category, &entity)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn save_collection(state: State<AppState>, name: String, ids: Vec<String>) -> Result<Value> {
    let mut s = state.lock()?;
    mods::save_collection(&mut s, &name, &ids)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn apply_collection(state: State<AppState>, id: String, enabled: bool) -> Result<Value> {
    let mut s = state.lock()?;
    mods::apply_collection(&mut s, &id, enabled)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn remove_collection(state: State<AppState>, id: String) -> Result<Value> {
    let mut s = state.lock()?;
    s.db.mod_folders.retain(|v| v["id"] != id);
    s.save()?;
    Ok(s.snapshot())
}

#[tauri::command]
async fn scan_mods(
    state: State<'_, AppState>,
    category: Option<String>,
    face_fix: Option<bool>,
) -> Result<Vec<fix::Issue>> {
    let s = state.lock()?;
    let opts = fix::FixOptions {
        face_fix: face_fix.unwrap_or(false),
    };
    Ok(fix::scan_with_options(&s, category.as_deref(), opts))
}

#[tauri::command]
async fn fix_mods(
    state: State<'_, AppState>,
    paths: Vec<String>,
    face_fix: Option<bool>,
) -> Result<Value> {
    let mut s = state.lock()?;
    let opts = fix::FixOptions {
        face_fix: face_fix.unwrap_or(false),
    };
    let count = fix::apply_with_options(&mut s, paths, opts)?;
    Ok(json!({"snapshot":s.snapshot(),"count":count}))
}

#[tauri::command]
fn orfix_status(state: State<AppState>) -> Result<fix::OrFixStatus> {
    let s = state.lock()?;
    Ok(fix::orfix_status(&s))
}

#[tauri::command]
async fn update_orfix(state: State<'_, AppState>) -> Result<fix::OrFixUpdateResult> {
    let mods_path = {
        let s = state.lock()?;
        PathBuf::from(&s.db.settings.mods_path)
    };
    let (updated, message) = fix::update_orfix(&mods_path).await?;
    let status = {
        let s = state.lock()?;
        fix::orfix_status(&s)
    };
    Ok(fix::OrFixUpdateResult {
        updated,
        message,
        status,
    })
}

#[tauri::command]
async fn scan_gi72(
    state: State<'_, AppState>,
    category: Option<String>,
) -> Result<Vec<gi_fix::GiFixIssue>> {
    let s = state.lock()?;
    Ok(gi_fix::scan(&s, category.as_deref()))
}

#[tauri::command]
async fn apply_gi72(state: State<'_, AppState>, paths: Vec<String>) -> Result<Value> {
    let mut s = state.lock()?;
    let count = gi_fix::apply(&mut s, paths)?;
    Ok(json!({"snapshot": s.snapshot(), "count": count}))
}

#[tauri::command]
fn undo_fix(state: State<AppState>, id: String) -> Result<Value> {
    let mut s = state.lock()?;
    fix::undo(&mut s, &id)?;
    Ok(s.snapshot())
}

#[tauri::command]
fn game_status(state: State<AppState>) -> Result<Value> {
    let s = state
        .store
        .try_lock()
        .map_err(|_| "Đang xử lý kho dữ liệu".to_owned())?;
    Ok(
        json!({"running":!game::running(&s.db.settings.game_exe).is_empty(),"loaderRunning":!game::running(&s.db.settings.loader_exe).is_empty(),"legacyLauncherRunning":game::legacy_launcher_running(),"launching":state.launching.load(Ordering::SeqCst),"macroRunning":state.macro_running.load(Ordering::SeqCst),"storyRunning":state.story_running.load(Ordering::SeqCst),"storyClicks":state.story_clicks.load(Ordering::Relaxed),"memory":game::memory()}),
    )
}

#[tauri::command]
async fn launch_game(state: State<'_, AppState>) -> Result<()> {
    let settings = {
        let s = state.lock()?;
        if !portable::loader_ready(&s.db.settings) {
            return Err("Thiếu thành phần 3DMigoto. Vào Cài đặt và chọn Dùng bản tích hợp.".into());
        }
        portable::sync_target(s.root(), &s.db.settings)?;
        s.db.settings.clone()
    };
    if state.launching.swap(true, Ordering::SeqCst) {
        return Err("Game đang khởi chạy".into());
    }
    let result = game::launch(settings).await;
    state.launching.store(false, Ordering::SeqCst);
    result
}

#[tauri::command]
fn stop_game(state: State<AppState>) -> Result<()> {
    let path = state.lock()?.db.settings.game_exe.clone();
    game::stop(&path)
}

#[tauri::command]
fn save_macro(state: State<AppState>, mut data: Value, pro: bool) -> Result<Value> {
    let mut s = state.lock()?;
    if data["name"].as_str().unwrap_or("").trim().is_empty() {
        return Err("Hãy nhập tên macro".into());
    }
    if data["id"].as_str().unwrap_or("").is_empty() {
        data["id"] = json!(store::id());
    }
    let target = if pro {
        &mut s.db.macro_pros
    } else {
        &mut s.db.macros
    };
    if let Some(index) = target.iter().position(|m| m["id"] == data["id"]) {
        target[index] = data;
    } else {
        target.push(data);
    }
    s.save()?;
    Ok(s.snapshot())
}

#[tauri::command]
fn remove_macro(state: State<AppState>, id: String, pro: bool) -> Result<Value> {
    let mut s = state.lock()?;
    let target = if pro {
        &mut s.db.macro_pros
    } else {
        &mut s.db.macros
    };
    target.retain(|m| m["id"] != id);
    s.save()?;
    Ok(s.snapshot())
}

#[tauri::command]
async fn play_macro(state: State<'_, AppState>, id: String, pro: bool) -> Result<()> {
    let (data, path) = {
        let s = state.lock()?;
        let list = if pro { &s.db.macro_pros } else { &s.db.macros };
        (
            list.iter()
                .find(|v| v["id"] == id)
                .cloned()
                .ok_or("Không tìm thấy macro")?,
            s.db.settings.game_exe.clone(),
        )
    };
    if state.macro_running.swap(true, Ordering::SeqCst) {
        return Err("Macro đang chạy".into());
    }
    state.cancel_macro.store(false, Ordering::SeqCst);
    for _ in 0..30 {
        if state.cancel_macro.load(Ordering::SeqCst) {
            state.macro_running.store(false, Ordering::SeqCst);
            return Ok(());
        }
        tokio::time::sleep(Duration::from_millis(100)).await;
    }
    let result = game::play_macro(data, path, &state.cancel_macro).await;
    state.macro_running.store(false, Ordering::SeqCst);
    result
}

#[tauri::command]
fn cancel_macro(state: State<AppState>) {
    state.cancel_macro.store(true, Ordering::SeqCst);
}

#[tauri::command]
fn hoyolab_add(state: State<AppState>, name: String, cookie: String) -> Result<Value> {
    if name.trim().is_empty() || cookie.trim().is_empty() || cookie.contains(['\r', '\n']) {
        return Err("Tên hoặc cookie không hợp lệ".into());
    }
    if !(cookie.contains("ltuid") && cookie.contains("ltoken")) {
        return Err("Cookie thiếu ltuid hoặc ltoken".into());
    }
    let mut s = state.lock()?;
    if s.file.is_none() {
        return Err("Hãy thiết lập kho dữ liệu trước".into());
    }
    let cfg =
        s.db.settings
            .extra
            .entry("hoYoLabCheckIn")
            .or_insert(json!({}));
    if !cfg.is_object() {
        *cfg = json!({});
    }
    if !cfg["accounts"].is_array() {
        cfg["accounts"] = json!([]);
    }
    let list = cfg["accounts"]
        .as_array_mut()
        .ok_or("Dữ liệu tài khoản không hợp lệ")?;
    if list.len() >= 5 {
        return Err("Tối đa 5 tài khoản".into());
    }
    let id = store::id();
    list.push(json!({"id":id,"name":name,"cookie":cookie.trim(),"actId":"e202102251931481"}));
    if cfg["mainAccountId"].as_str().unwrap_or("").is_empty() {
        cfg["mainAccountId"] = json!(id);
    }
    s.save()?;
    Ok(s.snapshot())
}

#[tauri::command]
async fn hoyolab_checkin(state: State<'_, AppState>, id: usize) -> Result<Value> {
    let account = {
        let s = state.lock()?;
        s.db.settings
            .extra
            .get("hoYoLabCheckIn")
            .and_then(|v| v["accounts"].get(id))
            .cloned()
            .ok_or("Không tìm thấy tài khoản")?
    };
    let cookie = account["cookie"]
        .as_str()
        .ok_or("Tài khoản chưa có cookie")?;
    let act = account["actId"]
        .as_str()
        .filter(|s| !s.is_empty())
        .unwrap_or("e202102251931481");
    let response:Value=reqwest::Client::builder().redirect(reqwest::redirect::Policy::none()).timeout(Duration::from_secs(20)).build().map_err(store::err)?
        .post("https://sg-hk4e-api.hoyolab.com/event/sol/sign").query(&[("lang","en-us"),("act_id",act)])
        .header("Cookie",cookie).header("Origin","https://act.hoyolab.com").header("Referer","https://act.hoyolab.com/")
        .header("User-Agent","Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/124.0.0.0 Safari/537.36")
        .header("x-rpc-language","en-us").header("x-rpc-client_type","4").header("x-rpc-app_version","2.34.1")
        .send().await.map_err(|_|"Không kết nối được HoYoLAB".to_string())?.error_for_status().map_err(store::err)?.json().await.map_err(store::err)?;
    let code = response["retcode"].as_i64().unwrap_or(-1);
    let success = matches!(code, 0 | -5003);
    let message = match code {
        0 => "Điểm danh thành công".to_owned(),
        -5003 => "Hôm nay đã điểm danh".to_owned(),
        _ => format!(
            "HoYoLAB: {} ({code})",
            response["message"].as_str().unwrap_or("Điểm danh thất bại")
        ),
    };
    let mut s = state.lock()?;
    if let Some(list) =
        s.db.settings
            .extra
            .get_mut("hoYoLabCheckIn")
            .and_then(|v| v["accounts"].as_array_mut())
    {
        if let Some(target) = list.iter_mut().find(|a| a["id"] == account["id"]) {
            target["lastResult"] = json!(message);
            target["lastSuccess"] = json!(success);
            if success {
                target["lastCheckInUtc"] = json!(store::now());
            }
        }
    }
    s.save()?;
    Ok(json!({"snapshot":s.snapshot(),"success":success,"message":message}))
}

#[tauri::command]
fn hoyolab_remove(state: State<AppState>, id: usize) -> Result<Value> {
    let mut s = state.lock()?;
    let old = s.db.clone();
    if let Some(list) =
        s.db.settings
            .extra
            .get_mut("hoYoLabCheckIn")
            .and_then(|v| v["accounts"].as_array_mut())
    {
        if id >= list.len() {
            return Err("Không tìm thấy tài khoản".into());
        }
        list.remove(id);
    } else {
        return Err("Không tìm thấy tài khoản".into());
    }
    if let Err(e) = s.save() {
        s.db = old;
        return Err(e);
    }
    Ok(s.snapshot())
}

#[tauri::command]
async fn hoyolab_checkin_all(state: State<'_, AppState>) -> Result<Value> {
    let count = {
        let s = state.lock()?;
        s.db.settings
            .extra
            .get("hoYoLabCheckIn")
            .and_then(|v| v["accounts"].as_array())
            .map_or(0, Vec::len)
    };
    if count == 0 {
        return Err("Chưa có tài khoản HoYoLAB nào".into());
    }
    let mut ok_count = 0usize;
    let mut messages = Vec::new();
    for idx in 0..count {
        match hoyolab_checkin(state.clone(), idx).await {
            Ok(v) => {
                if v["success"].as_bool().unwrap_or(false) {
                    ok_count += 1;
                }
                if let Some(m) = v["message"].as_str() {
                    messages.push(format!("#{}: {m}", idx + 1));
                }
            }
            Err(e) => messages.push(format!("#{}: {e}", idx + 1)),
        }
    }
    let snapshot = state.lock()?.snapshot();
    Ok(json!({
        "snapshot": snapshot,
        "success": ok_count == count,
        "message": format!("Điểm danh {ok_count}/{count} tài khoản ({})", messages.join(" · "))
    }))
}

#[tauri::command]
async fn story_start(
    state: State<'_, AppState>,
    interval: u64,
    threshold: f64,
    first: bool,
) -> Result<()> {
    let path = state.lock()?.db.settings.game_exe.clone();
    if !Path::new(&path).is_file() {
        return Err("Hãy chọn file game trong Cài đặt".into());
    }
    if state.story_running.swap(true, Ordering::SeqCst) {
        return Err("Auto Skip đang chạy".into());
    }
    state.cancel_story.store(false, Ordering::SeqCst);
    state.story_clicks.store(0, Ordering::Relaxed);
    let result = story::run(
        path,
        interval,
        threshold,
        first,
        &state.cancel_story,
        &state.story_clicks,
    )
    .await;
    state.story_running.store(false, Ordering::SeqCst);
    result
}

#[tauri::command]
fn story_stop(state: State<AppState>) {
    state.cancel_story.store(true, Ordering::SeqCst);
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .setup(|app| {
            let base = exe_dir().map_err(std::io::Error::other)?;
            let directory = portable::root(&base, app.path().app_local_data_dir()?);
            let mut store = Store::new(directory);
            if let Err(error) = portable::initialize(&mut store, &base) {
                store.startup_warning = Some(format!("Không thể thiết lập launcher. {error}"));
            }
            app.manage(AppState {
                store: Mutex::new(store),
                launching: AtomicBool::new(false),
                macro_running: AtomicBool::new(false),
                cancel_macro: AtomicBool::new(false),
                story_running: AtomicBool::new(false),
                cancel_story: AtomicBool::new(false),
                story_clicks: AtomicU32::new(0),
            });
            if let Some(window) = app.get_webview_window("main") {
                window.set_zoom(1.0)?;
            }
            let show = MenuItem::with_id(app, "show", "Mở HoYo Launcher", true, None::<&str>)?;
            let quit = MenuItem::with_id(app, "quit", "Thoát", true, None::<&str>)?;
            let menu = Menu::with_items(app, &[&show, &quit])?;
            let mut tray = TrayIconBuilder::new()
                .menu(&menu)
                .tooltip("HoYo Launcher Mods")
                .on_menu_event(|app, event| match event.id.as_ref() {
                    "show" => {
                        if let Some(w) = app.get_webview_window("main") {
                            let _ = w.unminimize();
                            let _ = w.show();
                            let _ = w.set_focus();
                        }
                    }
                    "quit" => app.exit(0),
                    _ => {}
                })
                .on_tray_icon_event(|tray, event| {
                    if let TrayIconEvent::Click {
                        button: MouseButton::Left,
                        button_state: MouseButtonState::Up,
                        ..
                    } = event
                    {
                        if let Some(w) = tray.app_handle().get_webview_window("main") {
                            let _ = w.unminimize();
                            let _ = w.show();
                            let _ = w.set_focus();
                        }
                    }
                });
            if let Some(icon) = app.default_window_icon() {
                tray = tray.icon(icon.clone());
            }
            let _ = tray.build(app)?;
            Ok(())
        })
        .on_window_event(|window, event| {
            let state = window.state::<AppState>();
            match event {
                WindowEvent::CloseRequested { api, .. } => {
                    if state.lock().is_ok_and(|s| s.db.settings.close_to_tray) {
                        api.prevent_close();
                        let _ = window.hide();
                    }
                }
                WindowEvent::Resized(_) => {
                    if window.is_minimized().unwrap_or(false)
                        && state.lock().is_ok_and(|s| s.db.settings.minimize_to_tray)
                    {
                        let _ = window.hide();
                    }
                }
                _ => {}
            }
        })
        .invoke_handler(tauri::generate_handler![
            snapshot,
            detect_game,
            bundled_loader,
            open_database,
            save_settings,
            save_ui_prefs,
            add_entity,
            import_mods,
            sync_library,
            update_mod,
            toggle_mod,
            pin_mod,
            trash_mod,
            restore_mod,
            delete_trash,
            empty_trash,
            save_collection,
            apply_collection,
            remove_collection,
            scan_mods,
            fix_mods,
            scan_gi72,
            apply_gi72,
            orfix_status,
            update_orfix,
            undo_fix,
            game_status,
            launch_game,
            stop_game,
            save_macro,
            remove_macro,
            play_macro,
            cancel_macro,
            hoyolab_add,
            hoyolab_remove,
            hoyolab_checkin,
            hoyolab_checkin_all,
            story_start,
            story_stop,
            tools::image_data,
            tools::open_folder,
            tools::open_service,
            tools::check_update,
            tools::gamebanana_info,
            tools::list_presets,
            tools::apply_preset,
            tools::pet_start,
            tools::pet_control
        ])
        .run(tauri::generate_context!())
        .expect("Không thể khởi chạy HoYo Launcher Mods");
}
