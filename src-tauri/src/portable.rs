use crate::{
    detection,
    store::{self, Database, Result, Settings, Store},
};
use std::{
    fs,
    io::{Cursor, Read},
    path::{Path, PathBuf},
};

const PACKAGE: &[u8] = include_bytes!("../assets/gimi-runtime.zip");
const LOADER: &str = "3DMigoto Loader.exe";

pub fn root(base: &Path, fallback: PathBuf) -> PathBuf {
    if let Some(path) = std::env::var_os("HOYO_LAUNCHER_CONFIG_DIR") {
        return path.into();
    }
    let dir = base.join("HoYoData");
    let probe = dir.join(format!(".write-{}", store::id()));
    if fs::create_dir_all(&dir)
        .and_then(|_| fs::File::create_new(&probe))
        .is_ok()
    {
        let _ = fs::remove_file(probe);
        dir
    } else {
        fallback.join("HoYoData")
    }
}

fn runtime(root: &Path) -> PathBuf {
    root.join("3DMigoto")
}

pub fn install(root: &Path) -> Result<()> {
    let dir = runtime(root);
    for subdir in ["Mods", "ShaderCache", "ShaderFixes"] {
        fs::create_dir_all(dir.join(subdir)).map_err(store::err)?;
    }
    let mut archive = zip::ZipArchive::new(Cursor::new(PACKAGE)).map_err(store::err)?;
    for index in 0..archive.len() {
        let mut entry = archive.by_index(index).map_err(store::err)?;
        let file = dir.join(
            entry
                .enclosed_name()
                .ok_or("Đường dẫn gói 3DMigoto không hợp lệ")?,
        );
        if file.is_file() && file.metadata().map_err(store::err)?.len() != 0 {
            continue;
        }
        let mut data = Vec::new();
        entry.read_to_end(&mut data).map_err(store::err)?;
        store::atomic_write(&file, &data).map_err(|e| format!("{}: {e}", file.display()))?;
    }
    Ok(())
}

pub fn loader_ready(settings: &Settings) -> bool {
    let loader = Path::new(&settings.loader_exe);
    loader.is_file()
        && Path::new(&settings.mods_path).is_dir()
        && ["d3dx.ini", "d3d11.dll", "d3dcompiler_46.dll"]
            .iter()
            .all(|name| {
                loader
                    .with_file_name(name)
                    .metadata()
                    .is_ok_and(|m| m.is_file() && m.len() > 0)
            })
}

pub fn use_bundled(settings: &mut Settings, root: &Path) {
    settings.loader_exe = runtime(root).join(LOADER).to_string_lossy().into_owned();
    settings.mods_path = runtime(root).join("Mods").to_string_lossy().into_owned();
}

// Only update the managed copy. Preserve comments, key bindings and line endings.
pub fn sync_target(root: &Path, settings: &Settings) -> Result<()> {
    if Path::new(&settings.loader_exe) != runtime(root).join(LOADER)
        || !detection::valid(Path::new(&settings.game_exe))
    {
        return Ok(());
    }
    let ini = runtime(root).join("d3dx.ini");
    let text = fs::read_to_string(&ini).map_err(store::err)?;
    let mut in_loader = false;
    let mut offset = 0;
    for raw in text.split_inclusive('\n') {
        let line = raw.trim();
        if line.starts_with('[') {
            in_loader = line.eq_ignore_ascii_case("[Loader]");
        } else if in_loader {
            if let Some((key, value)) = line.split_once('=') {
                if key.trim().eq_ignore_ascii_case("target") {
                    if value.trim() == settings.game_exe {
                        return Ok(());
                    }
                    let mut updated = text.clone();
                    let start = offset + raw.find('=').unwrap() + 1;
                    let end = offset + raw.trim_end_matches(['\r', '\n']).len();
                    updated.replace_range(start..end, &format!(" {}", settings.game_exe));
                    return store::atomic_write(&ini, updated.as_bytes());
                }
            }
        }
        offset += raw.len();
    }
    Err("Thiếu target trong [Loader] của 3DMigoto\\d3dx.ini".into())
}

pub fn initialize(store: &mut Store, base: &Path) -> Result<()> {
    let root = store.root().to_owned();
    install(&root)?;
    let data = root.join("Data Mods");
    for category in ["Characters", "Weapons", "Effects"] {
        fs::create_dir_all(data.join(category)).map_err(store::err)?;
    }
    if store.file.is_none() {
        store.create(Settings {
            data_path: data.to_string_lossy().into_owned(),
            launch_delay: 1500,
            theme: "dark".into(),
            ..Default::default()
        })?;
    }
    configure(store, base)
}

pub fn configure(store: &mut Store, base: &Path) -> Result<()> {
    let root = store.root().to_owned();
    let settings = &mut store.db.settings;
    let previous = (
        settings.game_exe.clone(),
        settings.loader_exe.clone(),
        settings.mods_path.clone(),
    );
    if !Path::new(&settings.loader_exe).is_file() {
        use_bundled(settings, &root);
    } else if !Path::new(&settings.mods_path).is_dir() {
        let dir = Path::new(&settings.loader_exe).with_file_name("Mods");
        if dir.is_dir() {
            settings.mods_path = dir.to_string_lossy().into_owned();
        }
    }
    if !detection::valid(Path::new(&settings.game_exe)) {
        if let Some(exe) = detection::detect(base) {
            settings.game_exe = exe.to_string_lossy().into_owned();
        }
    }
    sync_target(&root, settings)?;
    if store.file.as_deref() == Some(&root.join("Data Mods/datalauncher.json"))
        && previous
            != (
                settings.game_exe.clone(),
                settings.loader_exe.clone(),
                settings.mods_path.clone(),
            )
    {
        store.save()?;
    }
    Ok(())
}

// A copied portable database must use its own files even if the original still exists.
pub fn relocate(db: &mut Database, root: &Path) -> Result<bool> {
    let old = PathBuf::from(&db.settings.data_path);
    let data = root.join("Data Mods");
    if old == data
        || !old.is_absolute()
        || old
            .file_name()
            .is_none_or(|n| !n.eq_ignore_ascii_case("Data Mods"))
    {
        return Ok(false);
    }
    let Some(previous) = old.parent() else {
        return Ok(false);
    };
    let rebase = |s: &mut String| {
        if let Ok(relative) = Path::new(s).strip_prefix(previous) {
            if relative.starts_with("Data Mods") || relative.starts_with("3DMigoto") {
                *s = root.join(relative).to_string_lossy().into_owned();
            }
        }
    };
    rebase(&mut db.settings.data_path);
    rebase(&mut db.settings.loader_exe);
    rebase(&mut db.settings.mods_path);
    rebase(&mut db.settings.hero_image);
    rebase(&mut db.settings.background_image);
    rebase(&mut db.settings.starluxe_dir);
    rebase(&mut db.settings.pet_exe);
    rebase(&mut db.settings.pet_model);
    for group in db
        .characters
        .values_mut()
        .chain(db.weapons.values_mut())
        .chain(db.effects.values_mut())
    {
        rebase(&mut group.icon);
        rebase(&mut group.thumb);
        for item in &mut group.mods {
            rebase(&mut item.folder);
            rebase(&mut item.icon);
            rebase(&mut item.thumb);
        }
    }
    for item in &mut db.unsorted {
        rebase(&mut item.folder);
        rebase(&mut item.icon);
        rebase(&mut item.thumb);
    }
    fn move_paths(value: &mut serde_json::Value, rebase: &impl Fn(&mut String)) {
        match value {
            serde_json::Value::String(s) => rebase(s),
            serde_json::Value::Array(a) => a.iter_mut().for_each(|v| move_paths(v, rebase)),
            serde_json::Value::Object(o) => o.values_mut().for_each(|v| move_paths(v, rebase)),
            _ => {}
        }
    }
    for entry in db.trash.iter_mut().chain(db.fix_history.iter_mut()) {
        move_paths(entry, &rebase);
    }
    if Path::new(&db.settings.mods_path) == runtime(root).join("Mods") {
        crate::mods::relocate_links(db, &old, &data)?;
    }
    Ok(true)
}
