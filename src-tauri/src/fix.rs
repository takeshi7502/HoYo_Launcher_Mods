use crate::store::{self, Result, Store};
use encoding_rs::WINDOWS_1252;
use regex::Regex;
use serde::Serialize;
use serde_json::json;
use std::{
    fs,
    path::{Path, PathBuf},
};
use walkdir::WalkDir;

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Issue {
    pub path: String,
    pub mod_name: String,
    pub line: usize,
    pub severity: String,
    pub message: String,
    pub fixable: bool,
}

fn decode(bytes: &[u8]) -> Option<(String, bool)> {
    let bom = bytes.starts_with(&[0xef, 0xbb, 0xbf]);
    let payload = if bom { &bytes[3..] } else { bytes };
    String::from_utf8(payload.to_vec()).ok().map(|s| (s, bom))
}

// Chỉ thêm run khi nhận diện một nhóm texture rõ ràng trong section.
fn missing_runs(text: &str) -> Vec<(usize, &'static str)> {
    let slot = Regex::new(r"(?i)^\s*ps-t(\d+)\s*=\s*([^;#]+)").unwrap();
    let mut result = Vec::new();
    let mut start = 0;
    let mut slots = Vec::new();
    let mut existing = false;
    let mut last_slot = None;
    let mut eligible = false;
    for (i, line) in text.lines().chain(std::iter::once("[end]")).enumerate() {
        if line.trim_start().starts_with('[') {
            let normal = slots == [(0, "normal"), (1, "diffuse"), (2, "light")];
            let no_normal = slots == [(0, "diffuse"), (1, "light")];
            if eligible && !existing && (normal || no_normal) {
                if let Some(index) = last_slot {
                    result.push((
                        index + 1,
                        if normal {
                            r"run = CommandList\global\ORFix\ORFix"
                        } else {
                            r"run = CommandList\global\ORFix\NNFix"
                        },
                    ));
                }
            }
            start = i;
            slots.clear();
            existing = false;
            last_slot = None;
            let header = line.trim_start().to_ascii_lowercase();
            eligible = header.starts_with("[textureoverride") || header.starts_with("[commandlist");
        } else if i > start {
            let lower = line.to_ascii_lowercase();
            if lower.trim_start().starts_with("run")
                && (lower.contains("orfix") || lower.contains("nnfix") || lower.contains("gimi"))
            {
                existing = true;
            }
            if let Some(c) = slot.captures(line) {
                let value = c[2].to_ascii_lowercase();
                let kind = if value.contains("normalmap") {
                    "normal"
                } else if value.contains("diffuse") {
                    "diffuse"
                } else if value.contains("lightmap") {
                    "light"
                } else {
                    "other"
                };
                slots.push((c[1].parse::<u32>().unwrap_or(u32::MAX), kind));
                last_slot = Some(i);
            }
        }
    }
    result
}

pub fn scan(store: &Store, category: Option<&str>) -> Vec<Issue> {
    let file_re = Regex::new(r"(?i)^\s*filename\s*=\s*([^;#]+)").unwrap();
    let mut result = vec![];
    for item in store.db.mods() {
        if category.is_some_and(|c| c != item.category) {
            continue;
        }
        if !item.exists {
            result.push(Issue {
                path: item.item.folder,
                mod_name: item.item.name,
                line: 0,
                severity: "error".into(),
                message: "Không tìm thấy thư mục mod".into(),
                fixable: false,
            });
            continue;
        }
        for entry in WalkDir::new(&item.item.folder)
            .follow_links(false)
            .into_iter()
            .filter_entry(|entry| {
                entry.depth() == 0
                    || !entry
                        .file_name()
                        .to_string_lossy()
                        .to_ascii_lowercase()
                        .starts_with("disabled")
            })
            .filter_map(|e| e.ok())
            .filter(|e| e.file_type().is_file())
        {
            let p = entry.path();
            let extension = p
                .extension()
                .and_then(|e| e.to_str())
                .unwrap_or("")
                .to_ascii_lowercase();
            let mut add = |line, severity: &str, message: String, fixable| {
                result.push(Issue {
                    path: p.to_string_lossy().into_owned(),
                    mod_name: item.item.name.clone(),
                    line,
                    severity: severity.into(),
                    message,
                    fixable,
                })
            };
            if matches!(extension.as_str(), "ini" | "dds" | "buf" | "ib" | "vb")
                && entry.metadata().is_ok_and(|m| m.len() == 0)
            {
                add(0, "error", "Tệp có dung lượng 0 byte".into(), false);
                continue;
            }
            if extension == "dds" {
                if let Ok(data) = fs::read(p) {
                    if data.len() < 128 || !data.starts_with(b"DDS ") {
                        add(0, "error", "Header DDS không hợp lệ".into(), false);
                    }
                }
            }
            if extension != "ini" {
                continue;
            }
            let Ok(bytes) = fs::read(p) else {
                add(0, "error", "Không đọc được tệp".into(), false);
                continue;
            };
            let decoded = decode(&bytes);
            let text = decoded
                .as_ref()
                .map(|(s, _)| s.clone())
                .unwrap_or_else(|| WINDOWS_1252.decode(&bytes).0.into_owned());
            for (i, line) in text.lines().enumerate() {
                if let Some(c) = file_re.captures(line) {
                    let value = c[1].trim().trim_matches('"');
                    if !value.is_empty()
                        && !value.contains('$')
                        && !value.contains('*')
                        && !value.starts_with("Resource")
                    {
                        let file = p.parent().unwrap_or(Path::new("")).join(value);
                        if !file.exists() {
                            add(i + 1, "error", format!("Thiếu tài nguyên: {value}. Cần khôi phục file gốc hoặc sửa đường dẫn INI."), false);
                        }
                    }
                }
            }
            for (line, run) in missing_runs(&text) {
                add(
                    line,
                    "warning",
                    format!("Thiếu {}", run.split('\\').next_back().unwrap_or("run")),
                    decoded.is_some(),
                );
            }
        }
    }
    result
}

pub fn apply(store: &mut Store, selected: Vec<String>) -> Result<usize> {
    let issues = scan(store, None);
    let mut files = std::collections::BTreeSet::new();
    for issue in issues {
        if issue.fixable && selected.contains(&issue.path) {
            files.insert(issue.path);
        }
    }
    let mut backups = Vec::new();
    let mut changes = Vec::new();
    let history_id = store::id();
    for path in files {
        let path = PathBuf::from(path);
        let bytes = fs::read(&path).map_err(store::err)?;
        let Some((text, bom)) = decode(&bytes) else {
            continue;
        };
        let edits = missing_runs(&text);
        if edits.is_empty() {
            continue;
        }
        let newline = if text.contains("\r\n") { "\r\n" } else { "\n" };
        let mut lines: Vec<String> = text.lines().map(str::to_owned).collect();
        for (index, run) in edits.iter().rev() {
            lines.insert(*index, run.to_string());
        }
        let mut result = lines.join(newline);
        if text.ends_with('\n') {
            result.push_str(newline);
        }
        let mut data = Vec::new();
        if bom {
            data.extend_from_slice(&[0xef, 0xbb, 0xbf]);
        }
        data.extend_from_slice(result.as_bytes());
        let backup = PathBuf::from(format!("{}.{}.bak", path.display(), history_id));
        changes.push((path.clone(), backup.clone(), bytes, data.clone()));
        backups.push(json!({"file":path,"backup":backup,"after":base64::Engine::encode(&base64::engine::general_purpose::STANDARD,&data)}));
    }
    let count = backups.len();
    if count > 0 {
        for (_, backup, original, _) in &changes {
            store::atomic_write(backup, original)?;
        }
        let mut applied = 0;
        let old_history = store.db.fix_history.clone();
        let result = (|| -> Result<()> {
            for (path, _, original, after) in &changes {
                if fs::read(path).map_err(store::err)? != *original {
                    return Err(format!("Tệp {} đã thay đổi trong khi quét", path.display()));
                }
                store::atomic_write(path, after)?;
                applied += 1;
            }
            store.db.fix_history.insert(0,json!({"id":history_id,"timestampUtc":store::now(),"scopeLabel":"Rust - ORFix / NNFix","issueCount":count,"resultMessage":format!("Đã sửa {count} file"),"isUndone":false,"rustBackups":backups}));
            store.save()
        })();
        if let Err(error) = result {
            for (path, _, original, _) in changes.iter().take(applied).rev() {
                let _ = store::atomic_write(path, original);
            }
            store.db.fix_history = old_history;
            return Err(error);
        }
    }
    Ok(count)
}

pub fn undo(store: &mut Store, id: &str) -> Result<()> {
    let index = store
        .db
        .fix_history
        .iter()
        .position(|entry| entry["id"] == id)
        .ok_or("Không tìm thấy lịch sử")?;
    let entry = store.db.fix_history[index].clone();
    if entry["isUndone"] == true {
        return Err("Bản sửa đã được hoàn tác".into());
    }
    let backups = entry["rustBackups"]
        .as_array()
        .ok_or("Bản sửa cũ được tạo bởi launcher C#")?;
    for backup in backups {
        let path = Path::new(backup["file"].as_str().ok_or("Lịch sử không hợp lệ")?);
        let current = fs::read(path).map_err(store::err)?;
        let after = base64::Engine::encode(&base64::engine::general_purpose::STANDARD, &current);
        if backup["after"] != after {
            return Err(format!(
                "Tệp {} đã được chỉnh sửa sau khi fix",
                path.display()
            ));
        }
    }
    for backup in backups {
        let path = Path::new(backup["file"].as_str().ok_or("Lịch sử không hợp lệ")?);
        let original =
            fs::read(backup["backup"].as_str().ok_or("Thiếu bản sao lưu")?).map_err(store::err)?;
        store::atomic_write(path, &original)?;
    }
    store.db.fix_history[index]["isUndone"] = json!(true);
    store.save()
}
