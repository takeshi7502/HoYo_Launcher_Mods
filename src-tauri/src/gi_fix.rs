use crate::store::{self, Result, Store};
use serde::{Deserialize, Serialize};
use serde_json::json;
use std::{
    collections::{BTreeSet, HashMap},
    fs,
    path::{Path, PathBuf},
    sync::OnceLock,
};
use walkdir::WalkDir;

const DATA_JSON: &str = include_str!("../assets/gi-fix-72.json");

#[derive(Deserialize)]
struct HashEntry {
    old: String,
    new: String,
    #[serde(default)]
    label: String,
}

#[derive(Deserialize)]
struct RemapEntry {
    name: String,
    mapping: Vec<u32>,
}

#[derive(Deserialize)]
struct GiFixTables {
    v41: Vec<HashEntry>,
    v43: Vec<HashEntry>,
    v44_47: Vec<HashEntry>,
    v54: Vec<HashEntry>,
    v72: Vec<HashEntry>,
    remaps: HashMap<String, RemapEntry>,
}

fn tables() -> &'static GiFixTables {
    static TABLES: OnceLock<GiFixTables> = OnceLock::new();
    TABLES.get_or_init(|| {
        serde_json::from_str(DATA_JSON).expect("gi-fix-72.json phải là JSON hợp lệ")
    })
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct GiFixIssue {
    pub path: String,
    pub mod_name: String,
    pub versions: Vec<String>,
    pub message: String,
    pub replacements: usize,
    pub blend_files: usize,
    pub fixable: bool,
}

fn is_disabled_name(name: &str) -> bool {
    name.to_ascii_lowercase().starts_with("disabled")
}

fn is_ignored_ini(path: &Path) -> bool {
    if path.components().any(|c| {
        c.as_os_str()
            .to_string_lossy()
            .eq_ignore_ascii_case("BufferValues")
    }) {
        return true;
    }
    let name = path
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    matches!(
        name.as_str(),
        "orfix.ini" | "orfixapi.ini" | "texfx.ini" | "desktop.ini" | "ntuser.ini"
    ) || name.contains("disabled_backup")
}

fn decode_utf8(bytes: &[u8]) -> Option<(String, bool)> {
    let bom = bytes.starts_with(&[0xef, 0xbb, 0xbf]);
    let payload = if bom { &bytes[3..] } else { bytes };
    String::from_utf8(payload.to_vec()).ok().map(|s| (s, bom))
}

fn remap_blend_bytes(blend_data: &[u8], mapping: &[u32]) -> Result<Vec<u8>> {
    const STRIDE: usize = 32;
    if blend_data.is_empty() || blend_data.len() % STRIDE != 0 {
        return Err("Tệp blend.buf không đúng định dạng stride 32 byte".into());
    }
    let mut out = blend_data.to_vec();
    for chunk in out.chunks_exact_mut(STRIDE) {
        for slot in 0..4 {
            let w_off = slot * 4;
            let i_off = 16 + slot * 4;
            let weight = f32::from_le_bytes(chunk[w_off..w_off + 4].try_into().unwrap());
            let idx = u32::from_le_bytes(chunk[i_off..i_off + 4].try_into().unwrap());
            if weight != 0.0 && (idx as usize) < mapping.len() {
                let mapped = mapping[idx as usize];
                chunk[i_off..i_off + 4].copy_from_slice(&mapped.to_le_bytes());
            }
        }
    }
    Ok(out)
}

struct PlannedIni {
    new_text: String,
    versions: Vec<String>,
    changes: Vec<String>,
    replacements: usize,
    remap_key: Option<String>,
    blend_targets: Vec<PathBuf>,
}

fn same_folder_blends(dir: &Path) -> Vec<PathBuf> {
    let Ok(entries) = fs::read_dir(dir) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for entry in entries.flatten() {
        let p = entry.path();
        if !p.is_file() {
            continue;
        }
        let name = p
            .file_name()
            .and_then(|n| n.to_str())
            .unwrap_or("")
            .to_ascii_lowercase();
        if name.contains("blend") && name.ends_with(".buf") && !name.ends_with(".bak") {
            out.push(p);
        }
    }
    out.sort();
    out
}

fn apply_stage(
    data: &mut String,
    entries: &[HashEntry],
    ver: &str,
    versions: &mut Vec<String>,
    changes: &mut Vec<String>,
    replacements: &mut usize,
) -> bool {
    let mut stage_hit = false;
    for entry in entries {
        if entry.old != entry.new && data.contains(&entry.old) {
            *data = data.replace(&entry.old, &entry.new);
            *replacements += 1;
            stage_hit = true;
            if changes.len() < 4 {
                if entry.label.is_empty() {
                    changes.push(format!("[{ver}] {} -> {}", entry.old, entry.new));
                } else {
                    changes.push(format!(
                        "[{ver}] {}: {} -> {}",
                        entry.label, entry.old, entry.new
                    ));
                }
            }
        }
    }
    if stage_hit {
        versions.push(ver.to_owned());
    }
    stage_hit
}

fn plan_ini(text: &str, ini_dir: &Path) -> PlannedIni {
    let t = tables();
    let mut data = text.to_owned();
    let mut versions = Vec::new();
    let mut changes = Vec::new();
    let mut replacements = 0usize;

    let v41_changed = apply_stage(
        &mut data,
        &t.v41,
        "4.1",
        &mut versions,
        &mut changes,
        &mut replacements,
    );

    // Only remap blend.buf when v4.1 actually migrated a hash in this INI,
    // preventing accidental double-remapping on already-updated 4.1+ mods.
    let mut remap_key = None;
    let mut blend_targets = Vec::new();
    if v41_changed {
        for (trigger, remap) in &t.remaps {
            if data.contains(trigger) {
                let blends = same_folder_blends(ini_dir);
                if !blends.is_empty() {
                    remap_key = Some(trigger.clone());
                    changes.push(format!(
                        "[4.1 Blend VG] {} ({} tệp .buf)",
                        remap.name,
                        blends.len()
                    ));
                    blend_targets = blends;
                }
                break;
            }
        }
    }

    apply_stage(
        &mut data,
        &t.v43,
        "4.3",
        &mut versions,
        &mut changes,
        &mut replacements,
    );
    apply_stage(
        &mut data,
        &t.v44_47,
        "4.4–4.7",
        &mut versions,
        &mut changes,
        &mut replacements,
    );
    apply_stage(
        &mut data,
        &t.v54,
        "5.4",
        &mut versions,
        &mut changes,
        &mut replacements,
    );
    apply_stage(
        &mut data,
        &t.v72,
        "7.2",
        &mut versions,
        &mut changes,
        &mut replacements,
    );

    PlannedIni {
        new_text: data,
        versions,
        changes,
        replacements,
        remap_key,
        blend_targets,
    }
}

pub fn scan(store: &Store, category: Option<&str>) -> Vec<GiFixIssue> {
    let mut issues = Vec::new();
    for item in store.db.mods() {
        if category.is_some_and(|c| c != item.category) || !item.exists {
            continue;
        }
        for entry in WalkDir::new(&item.item.folder)
            .follow_links(false)
            .into_iter()
            .filter_entry(|e| e.depth() == 0 || !is_disabled_name(&e.file_name().to_string_lossy()))
            .filter_map(|e| e.ok())
            .filter(|e| {
                e.file_type().is_file()
                    && e.path()
                        .extension()
                        .and_then(|ext| ext.to_str())
                        .is_some_and(|ext| ext.eq_ignore_ascii_case("ini"))
            })
        {
            let p = entry.path();
            if is_ignored_ini(p) {
                continue;
            }
            let Ok(bytes) = fs::read(p) else {
                continue;
            };
            let Some((text, _)) = decode_utf8(&bytes) else {
                continue;
            };
            let dir = p.parent().unwrap_or(Path::new(""));
            let plan = plan_ini(&text, dir);
            if plan.replacements == 0 && plan.blend_targets.is_empty() {
                continue;
            }
            let mut summary = plan.changes.join("; ");
            if plan.replacements > 4 {
                summary.push_str(&format!(" (+{} hash khác)", plan.replacements - 4));
            }
            issues.push(GiFixIssue {
                path: p.to_string_lossy().into_owned(),
                mod_name: item.item.name.clone(),
                versions: plan.versions,
                message: summary,
                replacements: plan.replacements,
                blend_files: plan.blend_targets.len(),
                fixable: true,
            });
        }
    }
    issues
}

pub fn apply(store: &mut Store, selected: Vec<String>) -> Result<usize> {
    let issues = scan(store, None);
    let mut files = BTreeSet::new();
    for issue in issues {
        if issue.fixable && selected.contains(&issue.path) {
            files.insert(issue.path);
        }
    }

    let history_id = store::id();
    let mut backups = Vec::new();
    let mut changes: Vec<(PathBuf, PathBuf, Vec<u8>, Vec<u8>)> = Vec::new();
    let mut touched_blends = BTreeSet::new();
    let mut fixed_ini_count = 0usize;
    let mut fixed_blend_count = 0usize;

    for path_str in files {
        let path = PathBuf::from(&path_str);
        let orig_bytes = fs::read(&path).map_err(store::err)?;
        let Some((text, bom)) = decode_utf8(&orig_bytes) else {
            continue;
        };
        let dir = path.parent().unwrap_or(Path::new(""));
        let plan = plan_ini(&text, dir);
        if plan.new_text == text && plan.blend_targets.is_empty() {
            continue;
        }
        if plan.new_text != text {
            let mut out = Vec::new();
            if bom {
                out.extend_from_slice(&[0xef, 0xbb, 0xbf]);
            }
            out.extend_from_slice(plan.new_text.as_bytes());
            let backup = PathBuf::from(format!("{}.{}.bak", path.display(), history_id));
            backups.push(json!({
                "file": path,
                "backup": backup,
                "after": base64::Engine::encode(&base64::engine::general_purpose::STANDARD, &out)
            }));
            changes.push((path.clone(), backup, orig_bytes, out));
            fixed_ini_count += 1;
        }
        if let Some(ref key) = plan.remap_key {
            if let Some(remap) = tables().remaps.get(key) {
                for blend_path in plan.blend_targets {
                    if !touched_blends.insert(blend_path.clone()) {
                        continue;
                    }
                    let orig_blend = fs::read(&blend_path).map_err(store::err)?;
                    let new_blend = remap_blend_bytes(&orig_blend, &remap.mapping)?;
                    if new_blend != orig_blend {
                        let backup =
                            PathBuf::from(format!("{}.{}.bak", blend_path.display(), history_id));
                        backups.push(json!({
                            "file": blend_path,
                            "backup": backup,
                            "after": base64::Engine::encode(&base64::engine::general_purpose::STANDARD, &new_blend)
                        }));
                        changes.push((blend_path, backup, orig_blend, new_blend));
                        fixed_blend_count += 1;
                    }
                }
            }
        }
    }

    if changes.is_empty() {
        return Ok(0);
    }

    for (_, backup, original, _) in &changes {
        store::atomic_write(backup, original)?;
    }

    let mut applied = 0usize;
    let old_history = store.db.fix_history.clone();
    let result = (|| -> Result<()> {
        for (path, _, original, after) in &changes {
            if fs::read(path).map_err(store::err)? != *original {
                return Err(format!("Tệp {} đã thay đổi trong khi quét", path.display()));
            }
            store::atomic_write(path, after)?;
            applied += 1;
        }
        let msg = if fixed_blend_count > 0 {
            format!("Đã cập nhật {fixed_ini_count} INI + remap {fixed_blend_count} blend.buf")
        } else {
            format!("Đã cập nhật hash 3.6–7.2 cho {fixed_ini_count} tệp INI")
        };
        store.db.fix_history.insert(
            0,
            json!({
                "id": history_id,
                "timestampUtc": store::now(),
                "scopeLabel": "Rust - GI Fix 7.2 (3.6–7.2)",
                "issueCount": fixed_ini_count + fixed_blend_count,
                "resultMessage": msg,
                "isUndone": false,
                "rustBackups": backups
            }),
        );
        store.save()
    })();

    if let Err(error) = result {
        for (path, _, original, _) in changes.iter().take(applied).rev() {
            let _ = store::atomic_write(path, original);
        }
        store.db.fix_history = old_history;
        return Err(error);
    }

    Ok(fixed_ini_count)
}
