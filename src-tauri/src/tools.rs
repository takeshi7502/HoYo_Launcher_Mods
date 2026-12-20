use crate::store::Result;
use crate::{game, store};
use base64::{engine::general_purpose::STANDARD, Engine};
use serde_json::{json, Value};
use std::{fs, io::Write, path::Path, time::Duration};
use walkdir::WalkDir;

#[tauri::command]
pub fn image_data(path: String) -> Result<String> {
    let p = Path::new(&path);
    if !p.is_file() {
        return Err("Không tìm thấy tệp ảnh".into());
    }
    let ext = p
        .extension()
        .and_then(|v| v.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    let mime = match ext.as_str() {
        "jpg" | "jpeg" => "image/jpeg",
        "png" => "image/png",
        "webp" => "image/webp",
        "gif" => "image/gif",
        "bmp" => "image/bmp",
        _ => return Err("Định dạng ảnh không hỗ trợ".into()),
    };
    if fs::metadata(p).map_err(store::err)?.len() > 25 * 1024 * 1024 {
        return Err("Ảnh quá lớn (tối đa 25 MB)".into());
    }
    Ok(format!(
        "data:{mime};base64,{}",
        STANDARD.encode(fs::read(p).map_err(store::err)?)
    ))
}

#[tauri::command]
pub fn open_folder(path: String) -> Result<()> {
    let path = Path::new(&path);
    if !path.is_dir() {
        return Err("Thư mục không tồn tại".into());
    }
    open::that(path).map_err(store::err)
}

#[tauri::command]
pub fn open_service(service: String) -> Result<()> {
    let url = match service.as_str() {
        "hoyolab" => "https://www.hoyolab.com/",
        "checkin" => "https://act.hoyolab.com/ys/event/signin-sea-v3/index.html",
        "redeem" => "https://genshin.hoyoverse.com/en/gift",
        "database" => "https://paimon.moe/",
        "calculator" => "https://act.hoyolab.com/ys/event/calculator-sea/index.html",
        "gamebanana" => "https://gamebanana.com/games/8552",
        "releases" => "https://github.com/manh00937-ui/HoYo_Launcher_Mods/releases",
        "starluxe" => "https://github.com/manh00937-ui/HoYo_Launcher_Mods/releases/tag/StarLuxe",
        _ => return Err("Dịch vụ không hợp lệ".into()),
    };
    open::that(url).map_err(store::err)
}

#[tauri::command]
pub async fn check_update() -> Result<Value> {
    let response = reqwest::Client::new()
        .get("https://api.github.com/repos/manh00937-ui/HoYo_Launcher_Mods/releases/latest")
        .header("User-Agent", "HoYoLauncherMods/3.0")
        .timeout(Duration::from_secs(15))
        .send()
        .await
        .map_err(store::err)?
        .error_for_status()
        .map_err(store::err)?;
    let release: Value = response.json().await.map_err(store::err)?;
    Ok(
        json!({"version":release["tag_name"],"name":release["name"],"publishedAt":release["published_at"]}),
    )
}

#[tauri::command]
pub async fn gamebanana_info(url: String) -> Result<Value> {
    let url = reqwest::Url::parse(&url).map_err(store::err)?;
    if !matches!(
        url.host_str(),
        Some("gamebanana.com" | "www.gamebanana.com")
    ) {
        return Err("Hãy nhập link GameBanana hợp lệ".into());
    }
    let mut parts = url.path_segments().ok_or("Link không hợp lệ")?;
    if parts.next() != Some("mods") {
        return Err("Hãy nhập link gamebanana.com/mods/...".into());
    }
    let id = parts
        .next()
        .ok_or("Thiếu ID mod")?
        .parse::<u64>()
        .map_err(store::err)?;
    let json: Value = reqwest::Client::new()
        .get(format!(
            "https://gamebanana.com/apiv11/Mod/{id}/ProfilePage"
        ))
        .timeout(Duration::from_secs(20))
        .send()
        .await
        .map_err(store::err)?
        .error_for_status()
        .map_err(store::err)?
        .json()
        .await
        .map_err(store::err)?;
    Ok(
        json!({"id":id,"name":json["_sName"],"version":json["_sVersion"],"updated":json["_tsDateUpdated"],"files":json["_aFiles"].as_array().map(|a|a.iter().map(|f|json!({"name":f["_sFile"],"size":f["_nFilesize"]})).collect::<Vec<_>>()).unwrap_or_default()}),
    )
}

#[tauri::command]
pub fn list_presets(path: String) -> Result<Vec<String>> {
    let p = Path::new(&path);
    if !p.is_dir() {
        return Err("Chọn thư mục preset hợp lệ".into());
    }
    Ok(WalkDir::new(p)
        .max_depth(5)
        .follow_links(false)
        .into_iter()
        .filter_map(|e| e.ok())
        .filter(|e| {
            e.file_type().is_file()
                && e.path()
                    .extension()
                    .is_some_and(|ext| ext.eq_ignore_ascii_case("ini"))
        })
        .map(|e| e.path().to_string_lossy().into_owned())
        .collect())
}

#[tauri::command]
pub fn apply_preset(ini: String, preset: String) -> Result<()> {
    let ini = Path::new(&ini);
    let preset = Path::new(&preset);
    if !ini.is_file()
        || !preset.is_file()
        || !ini
            .file_name()
            .is_some_and(|v| v.eq_ignore_ascii_case("ReShade.ini"))
    {
        return Err("Cần chọn ReShade.ini và preset hợp lệ".into());
    }
    let text = fs::read_to_string(ini).map_err(store::err)?;
    let mut replaced = false;
    let mut lines = vec![];
    for line in text.lines() {
        if line.trim_start().starts_with("PresetPath=") {
            lines.push(format!("PresetPath={}", preset.display()));
            replaced = true;
        } else {
            lines.push(line.into());
        }
    }
    if !replaced {
        return Err("Không tìm thấy PresetPath trong ReShade.ini".into());
    }
    fs::copy(ini, ini.with_extension("ini.rust.bak")).map_err(store::err)?;
    store::atomic_write(ini, lines.join("\r\n").as_bytes())
}

#[tauri::command]
pub fn pet_start(exe: String, model: String) -> Result<()> {
    let file = Path::new(&exe);
    if !file
        .file_name()
        .is_some_and(|v| v.eq_ignore_ascii_case("AlyaPet.exe"))
    {
        return Err("Chọn AlyaPet.exe đã được publish".into());
    }
    if !model.is_empty() && (!Path::new(&model).is_file() || !model.ends_with(".model3.json")) {
        return Err("Chọn model .model3.json hợp lệ".into());
    }
    let args = if model.is_empty() {
        vec![]
    } else {
        vec![model]
    };
    game::spawn(&exe, &args)?;
    Ok(())
}

#[tauri::command]
pub fn pet_control(command: String) -> Result<()> {
    if command.contains(['\n', '\r'])
        || ![
            "show",
            "hide",
            "quit",
            "scale ",
            "clickthrough ",
            "mouse ",
            "sway ",
            "fps ",
        ]
        .iter()
        .any(|prefix| {
            if prefix.ends_with(' ') {
                command.starts_with(prefix)
            } else {
                &command == prefix
            }
        })
    {
        return Err("Lệnh pet không hợp lệ".into());
    }
    let mut pipe = fs::OpenOptions::new()
        .write(true)
        .open(r"\\.\pipe\AlyaPetControl")
        .map_err(store::err)?;
    writeln!(pipe, "{command}").map_err(store::err)
}
