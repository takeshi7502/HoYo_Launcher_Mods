use crate::store::{self, Database, ModItem, ModView, Result, Store};
use serde_json::{json, Value};
use std::{
    fs, io,
    path::{Path, PathBuf},
};
use walkdir::WalkDir;

fn link_path(db: &Database, item: &ModView) -> Result<PathBuf> {
    if db.settings.mods_path.trim().is_empty() {
        return Err("Hãy chọn thư mục Mods của 3DMigoto trong Cài đặt".into());
    }
    let root = PathBuf::from(&db.settings.mods_path);
    if !root.is_dir() {
        return Err("Thư mục Mods không tồn tại".into());
    }
    Ok(root.join(store::safe_name(&item.item.id)?))
}

fn linked(path: &Path, folder: &Path) -> bool {
    let Ok(target) = junction::get_target(path) else {
        return false;
    };
    match (target.canonicalize(), folder.canonicalize()) {
        (Ok(target), Ok(folder)) => target == folder,
        _ => target
            .to_string_lossy()
            .eq_ignore_ascii_case(&folder.to_string_lossy()),
    }
}

fn set_link(db: &Database, item: &ModView, enable: bool) -> Result<()> {
    let path = link_path(db, item)?;
    let folder = Path::new(&item.item.folder);
    if fs::symlink_metadata(&path).is_ok() {
        if !linked(&path, folder) {
            return Err(format!(
                "Vị trí {} đang chứa tệp hoặc liên kết khác",
                path.display()
            ));
        }
        if !enable {
            // RemoveDirectoryW removes the verified junction itself on NTFS.
            // junction::delete only clears its reparse data and leaves a directory.
            fs::remove_dir(&path).map_err(store::err)?;
        }
    } else if enable {
        if !folder.is_dir() {
            return Err("Thư mục mod không tồn tại".into());
        }
        junction::create(folder, &path).map_err(store::err)?;
    }
    Ok(())
}

pub fn relocate_links(db: &Database, old: &Path, data: &Path) -> Result<()> {
    fs::create_dir_all(&db.settings.mods_path).map_err(store::err)?;
    for item in db.mods().into_iter().filter(|m| m.item.enabled && m.exists) {
        let folder = Path::new(&item.item.folder);
        if !store::under(folder, data) {
            continue;
        }
        let Ok(relative) = folder.strip_prefix(data) else {
            continue;
        };
        let link = link_path(db, &item)?;
        // The junction crate requires a live target. read_link also works after a move.
        if fs::read_link(&link).is_ok_and(|target| {
            target
                .to_string_lossy()
                .trim_start_matches(r"\\?\")
                .eq_ignore_ascii_case(&old.join(relative).to_string_lossy())
        }) {
            fs::remove_dir(&link).map_err(store::err)?;
        }
        if fs::symlink_metadata(&link).is_err() {
            set_link(db, &item, true)?;
        }
    }
    Ok(())
}

pub fn reconcile(db: &mut Database) {
    for item in db.mods() {
        if let Ok(path) = link_path(db, &item) {
            let enabled = linked(&path, Path::new(&item.item.folder));
            if let Ok(mod_item) = db.find_mut(&item) {
                mod_item.enabled = enabled;
            }
        }
    }
}

pub fn toggle(store: &mut Store, id: &str, enable: bool) -> Result<()> {
    let item = store.db.find(id)?;
    let old = store.db.clone();
    let siblings: Vec<_> = if enable && item.category == "characters" {
        store
            .db
            .mods()
            .into_iter()
            .filter(|m| {
                m.category == item.category
                    && m.entity == item.entity
                    && m.item.id != id
                    && m.item.enabled
            })
            .collect()
    } else {
        vec![]
    };
    let mut changed = vec![];
    let result = (|| -> Result<()> {
        for sibling in &siblings {
            set_link(&store.db, sibling, false)?;
            changed.push((sibling.clone(), true));
            store.db.find_mut(sibling)?.enabled = false;
        }
        let was_enabled = linked(&link_path(&store.db, &item)?, Path::new(&item.item.folder));
        set_link(&store.db, &item, enable)?;
        changed.push((item.clone(), was_enabled));
        store.db.find_mut(&item)?.enabled = enable;
        store.db.recent_mods.retain(|m| m["id"] != id);
        store.db.recent_mods.insert(
            0,
            json!({"id":id,"name":item.item.name,"enabled":enable,"ts":store::now()}),
        );
        store.db.recent_mods.truncate(30);
        store.save()
    })();
    if result.is_err() {
        for (m, previous) in changed.iter().rev() {
            let _ = set_link(&old, m, *previous);
        }
        store.db = old;
        reconcile(&mut store.db);
    }
    result
}

fn copy_tree(source: &Path, target: &Path) -> Result<()> {
    for entry in WalkDir::new(source).follow_links(false) {
        let entry = entry.map_err(store::err)?;
        let relative = entry.path().strip_prefix(source).map_err(store::err)?;
        let dest = target.join(relative);
        if entry.file_type().is_dir() {
            fs::create_dir_all(dest).map_err(store::err)?;
        } else if entry.file_type().is_file() {
            fs::copy(entry.path(), dest).map_err(store::err)?;
        } else {
            return Err(format!(
                "Thư mục có liên kết không được hỗ trợ: {}",
                entry.path().display()
            ));
        }
    }
    Ok(())
}

fn extract_zip(source: &Path, target: &Path) -> Result<()> {
    let file = fs::File::open(source).map_err(store::err)?;
    let mut archive = zip::ZipArchive::new(file).map_err(store::err)?;
    for index in 0..archive.len() {
        let mut file = archive.by_index(index).map_err(store::err)?;
        let relative = file
            .enclosed_name()
            .ok_or("File nén chứa đường dẫn không an toàn")?;
        if file
            .unix_mode()
            .is_some_and(|mode| mode & 0o170000 == 0o120000)
        {
            return Err("File nén chứa liên kết tượng trưng".into());
        }
        let path = target.join(relative);
        if file.is_dir() {
            fs::create_dir_all(path).map_err(store::err)?;
        } else {
            if let Some(parent) = path.parent() {
                fs::create_dir_all(parent).map_err(store::err)?;
            }
            io::copy(
                &mut file,
                &mut fs::OpenOptions::new()
                    .write(true)
                    .create_new(true)
                    .open(path)
                    .map_err(store::err)?,
            )
            .map_err(store::err)?;
        }
    }
    Ok(())
}

pub fn first_image(root: &Path) -> String {
    WalkDir::new(root)
        .max_depth(3)
        .follow_links(false)
        .into_iter()
        .filter_map(|e| e.ok())
        .find(|e| {
            e.file_type().is_file()
                && matches!(
                    e.path()
                        .extension()
                        .and_then(|v| v.to_str())
                        .unwrap_or("")
                        .to_ascii_lowercase()
                        .as_str(),
                    "png" | "jpg" | "jpeg" | "webp"
                )
        })
        .map(|e| e.path().to_string_lossy().into_owned())
        .unwrap_or_default()
}

pub fn import(store: &mut Store, source: &Path, category: &str, entity: &str) -> Result<String> {
    if store.file.is_none() {
        return Err("Hãy thiết lập kho dữ liệu trước".into());
    }
    if !source.exists() {
        return Err("Không tìm thấy file hoặc thư mục mod".into());
    }
    let data = PathBuf::from(&store.db.settings.data_path);
    let parent = if category == "unsorted" {
        data.clone()
    } else {
        data.join(store::category_dir(category)?)
            .join(store::safe_name(entity)?)
    };
    fs::create_dir_all(&parent).map_err(store::err)?;
    if source.is_dir()
        && (source.canonicalize().map_err(store::err)?
            == parent.canonicalize().map_err(store::err)?
            || store::under(&parent, source))
    {
        return Err("Không thể sao chép thư mục vào chính nó".into());
    }
    let base = if source.is_dir() {
        source.file_name()
    } else {
        source.file_stem()
    }
    .and_then(|n| n.to_str())
    .ok_or("Tên mod không hợp lệ")?;
    let base = store::safe_name(base)?;
    let used = store.db.mods();
    let mut name = base.clone();
    let mut index = 2;
    while parent.join(&name).exists()
        || used.iter().any(|m| m.item.name.eq_ignore_ascii_case(&name))
    {
        name = format!("{base} ({index})");
        index += 1;
    }
    let target = parent.join(&name);
    let stage = parent.join(format!(".import-{}", store::id()));
    fs::create_dir(&stage).map_err(store::err)?;
    let extraction = if source.is_dir() {
        copy_tree(source, &stage)
    } else if source
        .extension()
        .is_some_and(|e| e.eq_ignore_ascii_case("zip"))
    {
        extract_zip(source, &stage)
    } else {
        Err("Định dạng này cần giải nén trước. Hỗ trợ thư mục và ZIP".into())
    };
    if let Err(error) = extraction {
        let _ = fs::remove_dir_all(&stage);
        return Err(error);
    }
    if let Err(error) = fs::rename(&stage, &target) {
        let _ = fs::remove_dir_all(&stage);
        return Err(store::err(error));
    }
    let item = ModItem {
        id: format!("{category}_{}", store::id()),
        name: name.clone(),
        folder: target.to_string_lossy().into_owned(),
        icon: first_image(&target),
        ..Default::default()
    };
    let old_db = store.db.clone();
    store.db.items_mut(category, entity)?.push(item);
    if let Err(e) = store.save() {
        store.db = old_db;
        let _ = fs::remove_dir_all(&target);
        return Err(e);
    }
    Ok(name)
}

pub fn trash(store: &mut Store, id: &str) -> Result<()> {
    let item = store.db.find(id)?;
    let original = PathBuf::from(&item.item.folder);
    let data = PathBuf::from(&store.db.settings.data_path);
    if !store::under(&original, &data) {
        return Err("Mod phải nằm trong kho Data Mods để chuyển vào thùng rác".into());
    }
    let was_enabled = item.item.enabled;
    let old_db = store.db.clone();
    let trash_root = data.join("Trash");
    fs::create_dir_all(&trash_root).map_err(store::err)?;
    let target = trash_root.join(store::id());
    if was_enabled {
        set_link(&store.db, &item, false)?;
    }
    if let Err(e) = fs::rename(&original, &target) {
        if was_enabled {
            let _ = set_link(&store.db, &item, true);
        }
        return Err(store::err(e));
    }
    store
        .db
        .items_mut(&item.category, &item.entity)?
        .retain(|m| m.id != id);
    store.db.trash.push(json!({"id":store::id(),"modName":item.item.name,"category":item.category,"entity":item.entity,
        "originalFolder":original,"trashFolder":target,"icon":item.item.icon,"deletedAt":store::now(),"rustItem":item.item}));
    if let Err(e) = store.save() {
        let _ = fs::rename(&target, &original);
        store.db = old_db;
        if was_enabled {
            let _ = set_link(&store.db, &item, true);
        }
        return Err(e);
    }
    Ok(())
}

pub fn restore(store: &mut Store, id: &str) -> Result<()> {
    let index = store
        .db
        .trash
        .iter()
        .position(|v| v["id"] == id)
        .ok_or("Không tìm thấy mục trong thùng rác")?;
    let entry = store.db.trash[index].clone();
    let from = PathBuf::from(
        entry["trashFolder"]
            .as_str()
            .ok_or("Thiếu thư mục thùng rác")?,
    );
    let to = PathBuf::from(
        entry["originalFolder"]
            .as_str()
            .ok_or("Thiếu thư mục gốc")?,
    );
    let root = PathBuf::from(&store.db.settings.data_path);
    let category = entry["category"].as_str().unwrap_or("unsorted");
    let entity = entry["entity"].as_str().unwrap_or("");
    store::category_dir(category)?;
    let parent = to.parent().ok_or("Đường dẫn gốc không hợp lệ")?;
    if !store::under(&from, &root)
        || !(parent == root || store::under(parent, &root))
        || to.exists()
    {
        return Err("Không thể khôi phục vì đường dẫn đích không hợp lệ hoặc đã tồn tại".into());
    }
    let old_db = store.db.clone();
    let mut item: ModItem =
        serde_json::from_value(entry["rustItem"].clone()).unwrap_or_else(|_| ModItem {
            name: entry["modName"].as_str().unwrap_or("Mod").into(),
            id: format!("{category}_{}", store::id()),
            ..Default::default()
        });
    item.folder = to.to_string_lossy().into_owned();
    item.enabled = false;
    fs::rename(&from, &to).map_err(store::err)?;
    item.icon = first_image(&to);
    store.db.items_mut(category, entity)?.push(item);
    store.db.trash.remove(index);
    if let Err(e) = store.save() {
        let _ = fs::rename(&to, &from);
        store.db = old_db;
        return Err(e);
    }
    Ok(())
}

pub fn save_collection(store: &mut Store, name: &str, ids: &[String]) -> Result<()> {
    let name = store::safe_name(name)?;
    let mut entries = Vec::<Value>::new();
    for id in ids {
        let item = store.db.find(id)?;
        entries
            .push(json!({"category":item.category,"entity":item.entity,"modName":item.item.name}));
    }
    store
        .db
        .mod_folders
        .push(json!({"id":store::id(),"name":name,"color":"#818cf8","mods":entries}));
    store.save()
}

pub fn apply_collection(store: &mut Store, id: &str, enabled: bool) -> Result<()> {
    let collection = store
        .db
        .mod_folders
        .iter()
        .find(|v| v["id"] == id)
        .ok_or("Không tìm thấy bộ sưu tập")?
        .clone();
    let entries = collection["mods"]
        .as_array()
        .ok_or("Bộ sưu tập không hợp lệ")?;
    let all = store.db.mods();
    let mut errors = vec![];
    for entry in entries {
        if let Some(item) = all.iter().find(|m| {
            entry["category"] == m.category
                && entry["entity"] == m.entity
                && entry["modName"] == m.item.name
        }) {
            if let Err(error) = toggle(store, &item.item.id, enabled) {
                errors.push(error);
            }
        } else {
            errors.push(format!("Thiếu mod {}", entry["modName"]));
        }
    }
    if errors.is_empty() {
        Ok(())
    } else {
        Err(errors.join("\n"))
    }
}
