use serde::{Deserialize, Serialize};
use serde_json::{json, Map, Value};
use std::{
    collections::BTreeMap,
    fs,
    path::{Path, PathBuf},
    time::{SystemTime, UNIX_EPOCH},
};
use uuid::Uuid;

pub type Result<T> = std::result::Result<T, String>;
pub const CATEGORIES: [&str; 4] = ["characters", "weapons", "effects", "unsorted"];

fn default_bg_opacity() -> f64 {
    0.82
}
fn default_layout() -> String {
    "list".into()
}
fn default_story_interval() -> u64 {
    250
}
fn default_story_threshold() -> f64 {
    0.86
}
fn default_true() -> bool {
    true
}
fn default_pet_scale() -> f64 {
    1.0
}
fn default_display_mode() -> String {
    "default".into()
}

#[derive(Clone, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct Settings {
    pub game_exe: String,
    pub loader_exe: String,
    pub mods_path: String,
    pub data_path: String,
    pub theme: String,
    pub launch_delay: u64,
    pub game_resolution: String,
    #[serde(default = "default_display_mode")]
    pub game_display_mode: String,
    pub hero_image: String,
    pub background_image: String,
    #[serde(default = "default_bg_opacity")]
    pub background_opacity: f64,
    #[serde(default = "default_layout")]
    pub library_layout: String,
    pub sidebar_collapsed: bool,
    pub face_fix: bool,
    pub starluxe_dir: String,
    pub starluxe_ini: String,
    #[serde(default = "default_story_interval")]
    pub story_interval: u64,
    #[serde(default = "default_story_threshold")]
    pub story_threshold: f64,
    #[serde(default = "default_true")]
    pub story_first: bool,
    pub pet_exe: String,
    pub pet_model: String,
    #[serde(default = "default_pet_scale")]
    pub pet_scale: f64,
    pub pet_click_through: bool,
    pub minimize_to_tray: bool,
    pub close_to_tray: bool,
    #[serde(flatten)]
    pub extra: Map<String, Value>,
}

impl Default for Settings {
    fn default() -> Self {
        Self {
            game_exe: String::new(),
            loader_exe: String::new(),
            mods_path: String::new(),
            data_path: String::new(),
            theme: "dark".into(),
            launch_delay: 1500,
            game_resolution: String::new(),
            game_display_mode: default_display_mode(),
            hero_image: String::new(),
            background_image: String::new(),
            background_opacity: default_bg_opacity(),
            library_layout: default_layout(),
            sidebar_collapsed: false,
            face_fix: false,
            starluxe_dir: String::new(),
            starluxe_ini: String::new(),
            story_interval: default_story_interval(),
            story_threshold: default_story_threshold(),
            story_first: true,
            pet_exe: String::new(),
            pet_model: String::new(),
            pet_scale: default_pet_scale(),
            pet_click_through: false,
            minimize_to_tray: false,
            close_to_tray: false,
            extra: Map::new(),
        }
    }
}

#[derive(Clone, Default, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct ModItem {
    pub id: String,
    pub name: String,
    pub folder: String,
    pub icon: String,
    pub thumb: String,
    pub enabled: bool,
    pub pinned: bool,
    #[serde(flatten)]
    pub extra: Map<String, Value>,
}

#[derive(Clone, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct Group {
    pub icon: String,
    pub thumb: String,
    pub mods: Vec<ModItem>,
    #[serde(flatten)]
    pub extra: Map<String, Value>,
}

#[derive(Clone, Default, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct Database {
    pub settings: Settings,
    pub characters: BTreeMap<String, Group>,
    pub weapons: BTreeMap<String, Group>,
    pub effects: BTreeMap<String, Group>,
    pub unsorted: Vec<ModItem>,
    pub mod_folders: Vec<Value>,
    pub trash: Vec<Value>,
    pub recent_mods: Vec<Value>,
    pub fix_history: Vec<Value>,
    pub macros: Vec<Value>,
    pub macro_pros: Vec<Value>,
    pub enabled_plugins: Vec<String>,
    #[serde(flatten)]
    pub extra: Map<String, Value>,
}

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ModView {
    #[serde(flatten)]
    pub item: ModItem,
    pub category: String,
    pub entity: String,
    pub exists: bool,
}

impl Database {
    pub fn groups(&self, category: &str) -> Result<&BTreeMap<String, Group>> {
        match category {
            "characters" => Ok(&self.characters),
            "weapons" => Ok(&self.weapons),
            "effects" => Ok(&self.effects),
            _ => Err("Danh mục không hợp lệ".into()),
        }
    }

    pub fn groups_mut(&mut self, category: &str) -> Result<&mut BTreeMap<String, Group>> {
        match category {
            "characters" => Ok(&mut self.characters),
            "weapons" => Ok(&mut self.weapons),
            "effects" => Ok(&mut self.effects),
            _ => Err("Danh mục không hợp lệ".into()),
        }
    }

    pub fn items_mut(&mut self, category: &str, entity: &str) -> Result<&mut Vec<ModItem>> {
        if category == "unsorted" {
            return Ok(&mut self.unsorted);
        }
        Ok(&mut self
            .groups_mut(category)?
            .entry(entity.to_owned())
            .or_default()
            .mods)
    }

    pub fn mods(&self) -> Vec<ModView> {
        let mut result = Vec::new();
        for category in &CATEGORIES[..3] {
            if let Ok(groups) = self.groups(category) {
                for (entity, group) in groups {
                    result.extend(group.mods.iter().map(|item| ModView {
                        item: item.clone(),
                        category: category.to_string(),
                        entity: entity.clone(),
                        exists: Path::new(&item.folder).is_dir(),
                    }));
                }
            }
        }
        result.extend(self.unsorted.iter().map(|item| ModView {
            item: item.clone(),
            category: "unsorted".into(),
            entity: String::new(),
            exists: Path::new(&item.folder).is_dir(),
        }));
        result
    }

    pub fn find(&self, id: &str) -> Result<ModView> {
        self.mods()
            .into_iter()
            .find(|item| item.item.id == id)
            .ok_or_else(|| "Không tìm thấy mod".into())
    }

    pub fn find_mut(&mut self, item: &ModView) -> Result<&mut ModItem> {
        self.items_mut(&item.category, &item.entity)?
            .iter_mut()
            .find(|m| m.id == item.item.id)
            .ok_or_else(|| "Không tìm thấy mod".into())
    }
}

pub struct Store {
    pub db: Database,
    pub file: Option<PathBuf>,
    pointer: PathBuf,
    pub startup_warning: Option<String>,
}

impl Store {
    pub fn new(config_dir: PathBuf) -> Self {
        let pointer = config_dir.join("database.json");
        let mut store = Self {
            db: Database::default(),
            file: None,
            pointer,
            startup_warning: None,
        };
        if store.pointer.exists() {
            let result = fs::read(&store.pointer)
                .map_err(err)
                .and_then(|bytes| serde_json::from_slice::<PathBuf>(&bytes).map_err(err))
                .and_then(|path| store.load(config_dir.join(path)));
            if let Err(message) = result {
                store.startup_warning = Some(format!("Không thể mở kho đã lưu. {message}"));
            }
        }
        store
    }

    pub fn root(&self) -> &Path {
        self.pointer.parent().unwrap()
    }

    pub fn load(&mut self, path: PathBuf) -> Result<()> {
        if !path.is_file() {
            return Err("Không tìm thấy datalauncher.json".into());
        }
        let bytes = fs::read(&path).map_err(err)?;
        let bytes = bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&bytes);
        let mut db: Database =
            serde_json::from_slice(bytes).map_err(|e| format!("Không đọc được dữ liệu: {e}"))?;
        let parent = path
            .parent()
            .ok_or("Đường dẫn cơ sở dữ liệu không hợp lệ")?;
        let moved = parent == self.root().join("Data Mods")
            && crate::portable::relocate(&mut db, self.root())?;
        if db.settings.data_path.is_empty() || !Path::new(&db.settings.data_path).is_dir() {
            db.settings.data_path = parent.to_string_lossy().into_owned();
        }
        for item in db.mods() {
            if !item.exists {
                let base = if item.category == "unsorted" {
                    parent.to_path_buf()
                } else {
                    parent
                        .join(category_dir(&item.category)?)
                        .join(&item.entity)
                };
                let candidate = base.join(&item.item.name);
                if candidate.is_dir() {
                    db.find_mut(&item)?.folder = candidate.to_string_lossy().into_owned();
                }
            }
        }
        let reference = path.strip_prefix(self.root()).unwrap_or(&path);
        let bytes = serde_json::to_vec(reference).map_err(err)?;
        if fs::read(&self.pointer).ok().as_deref() != Some(bytes.as_slice()) {
            atomic_write(&self.pointer, &bytes)?;
        }
        self.db = db;
        self.file = Some(path);
        if moved {
            self.save()?;
        }
        Ok(())
    }

    pub fn create(&mut self, settings: Settings) -> Result<()> {
        if settings.data_path.trim().is_empty() {
            return Err("Hãy chọn thư mục Data Mods".into());
        }
        let root = PathBuf::from(&settings.data_path);
        fs::create_dir_all(&root).map_err(err)?;
        let path = root.join("datalauncher.json");
        if path.exists() {
            return self.load(path);
        }
        let db = Database {
            settings,
            ..Default::default()
        };
        atomic_write(&path, &serde_json::to_vec_pretty(&db).map_err(err)?)?;
        self.load(path)
    }

    pub fn save(&self) -> Result<()> {
        let file = self
            .file
            .as_ref()
            .ok_or("Hãy thiết lập kho dữ liệu trước")?;
        let data = serde_json::to_vec_pretty(&self.db).map_err(err)?;
        // Giữ bản sao gần nhất của dữ liệu cũ trước khi thay thế file chính.
        if file.exists() {
            let backup = PathBuf::from(format!("{}.rust.bak", file.display()));
            fs::copy(file, backup).map_err(err)?;
        }
        atomic_write(file, &data)
    }

    pub fn snapshot(&self) -> Value {
        let settings = &self.db.settings;
        json!({
            "file": self.file, "configured": self.file.is_some(),
            "portableRoot": self.root(), "startupWarning": self.startup_warning,
            "gameReady": crate::detection::valid(Path::new(&settings.game_exe)),
            "loaderReady": crate::portable::loader_ready(settings),
            "settings": {
                "gameExe": settings.game_exe,
                "loaderExe": settings.loader_exe,
                "modsPath": settings.mods_path,
                "dataPath": settings.data_path,
                "theme": if settings.theme.is_empty() { "dark" } else { settings.theme.as_str() },
                "launchDelay": if settings.launch_delay == 0 { 1500 } else { settings.launch_delay },
                "gameResolution": settings.game_resolution,
                "gameDisplayMode": match settings.game_display_mode.as_str() {
                    "windowed" | "fullscreen" | "borderless" => settings.game_display_mode.as_str(),
                    _ => "default",
                },
                "heroImage": settings.hero_image,
                "backgroundImage": settings.background_image,
                "backgroundOpacity": settings.background_opacity.clamp(0.2, 1.0),
                "libraryLayout": if settings.library_layout == "grid" { "grid" } else { "list" },
                "sidebarCollapsed": settings.sidebar_collapsed,
                "faceFix": settings.face_fix,
                "starluxeDir": settings.starluxe_dir,
                "starluxeIni": settings.starluxe_ini,
                "storyInterval": settings.story_interval.clamp(100, 2000),
                "storyThreshold": settings.story_threshold.clamp(0.82, 0.95),
                "storyFirst": settings.story_first,
                "petExe": settings.pet_exe,
                "petModel": settings.pet_model,
                "petScale": settings.pet_scale.clamp(0.25, 2.0),
                "petClickThrough": settings.pet_click_through,
                "minimizeToTray": settings.minimize_to_tray,
                "closeToTray": settings.close_to_tray
            },
            "mods": self.db.mods(), "entities": {
                "characters": self.db.characters.keys().collect::<Vec<_>>(),
                "weapons":self.db.weapons.keys().collect::<Vec<_>>(),
                "effects":self.db.effects.keys().collect::<Vec<_>>()},
            "collections": self.db.mod_folders, "trash":self.db.trash,
            "recent": self.db.recent_mods, "history":self.db.fix_history,
            "macros": self.db.macros, "macroPros":self.db.macro_pros,
            "enabledPlugins":self.db.enabled_plugins,
            "accounts": account_summaries(settings),
        })
    }
}

fn account_summaries(settings: &Settings) -> Vec<Value> {
    let Some(accounts) = settings
        .extra
        .get("hoYoLabCheckIn")
        .and_then(|v| v.get("accounts"))
        .and_then(Value::as_array)
    else {
        return vec![];
    };
    accounts.iter().enumerate().map(|(i, a)| json!({"name": a.get("name").or_else(||a.get("nickname")).and_then(Value::as_str).unwrap_or("Tài khoản"), "id":i, "lastResult":a["lastResult"],"lastSuccess":a["lastSuccess"],"resin":a["noteCurrentResin"],"maxResin":a["noteMaxResin"] })).collect()
}

pub fn atomic_write(path: &Path, data: &[u8]) -> Result<()> {
    let dir = path.parent().ok_or("Đường dẫn không hợp lệ")?;
    fs::create_dir_all(dir).map_err(err)?;
    let temp = dir.join(format!(".hoyo-{}.tmp", id()));
    fs::write(&temp, data).map_err(err)?;
    if let Err(error) = fs::rename(&temp, path) {
        let _ = fs::remove_file(&temp);
        return Err(err(error));
    }
    Ok(())
}

pub fn id() -> String {
    Uuid::new_v4().simple().to_string()
}
pub fn now() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_secs()
}
pub fn err(e: impl std::fmt::Display) -> String {
    e.to_string()
}

pub fn category_dir(category: &str) -> Result<&'static str> {
    match category {
        "characters" => Ok("Characters"),
        "weapons" => Ok("Weapons"),
        "effects" => Ok("Effects"),
        "unsorted" => Ok(""),
        _ => Err("Danh mục không hợp lệ".into()),
    }
}

pub fn safe_name(name: &str) -> Result<String> {
    let name = name.trim().trim_end_matches(['.', ' ']);
    if name.is_empty()
        || name == "."
        || name == ".."
        || name
            .chars()
            .any(|ch| ch.is_control() || "<>:\"/\\|?*".contains(ch))
    {
        return Err("Tên không hợp lệ trên Windows".into());
    }
    let stem = name.split('.').next().unwrap_or("").to_ascii_uppercase();
    if ["CON", "PRN", "AUX", "NUL"].contains(&stem.as_str())
        || (stem.len() == 4
            && (stem.starts_with("COM") || stem.starts_with("LPT"))
            && stem.as_bytes()[3].is_ascii_digit())
    {
        return Err("Tên được Windows dành riêng".into());
    }
    Ok(name.to_owned())
}

pub fn under(path: &Path, root: &Path) -> bool {
    match (path.canonicalize(), root.canonicalize()) {
        (Ok(path), Ok(root)) => path != root && path.starts_with(root),
        _ => false,
    }
}
