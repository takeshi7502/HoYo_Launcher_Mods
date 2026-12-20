use crate::{
    fix, mods,
    store::{self, Settings, Store},
};
use serde_json::{json, Value};
use std::{fs, path::PathBuf};

#[test]
fn detect_only_game_installations() {
    let fixture = Fixture::new();
    let dir = fixture.0.join(r"HoYoPlay\games\Genshin Impact game");
    fs::create_dir_all(&dir).unwrap();
    let exe = dir.join("GenshinImpact.exe");
    fs::write(&exe, "fixture").unwrap();
    assert!(crate::detection::find_in(&fixture.0).is_none());
    fs::create_dir(dir.join("GenshinImpact_Data")).unwrap();
    assert_eq!(crate::detection::find_in(&fixture.0), Some(exe));
}

#[test]
fn portable_bootstrap_and_repair_preserve_settings() {
    let fixture = Fixture::new();
    let root = fixture.0.join("HoYoData");
    let exe = fixture.0.join("GenshinImpact.exe");
    fs::create_dir(fixture.0.join("GenshinImpact_Data")).unwrap();
    fs::write(&exe, "fixture").unwrap();
    let mut store = Store::new(root.clone());
    crate::portable::initialize(&mut store, &fixture.0).unwrap();
    let runtime = root.join("3DMigoto");
    assert!(crate::portable::loader_ready(&store.db.settings));
    assert!(runtime.join("Mods/ORFix.ini").is_file());
    assert!(runtime.join("ShaderFixes/help.ini").is_file());
    assert!(!runtime.join("Mods/57ReleaseVersion.exe").exists());
    assert!(root.join("Data Mods/datalauncher.json").is_file());
    store.db.settings.game_exe = exe.to_string_lossy().into_owned();
    store.db.settings.launch_delay = 2300;
    store.save().unwrap();
    let ini = runtime.join("d3dx.ini");
    fs::write(
        &ini,
        "[Other]\r\ntarget = keep\r\n[Loader]\r\ntarget = old\r\n; custom\r\n",
    )
    .unwrap();
    fs::remove_file(runtime.join("d3d11.dll")).unwrap();
    fs::write(runtime.join("Mods/custom.ini"), "untouched").unwrap();
    let mut reopened = Store::new(root.clone());
    crate::portable::initialize(&mut reopened, &fixture.0).unwrap();
    assert_eq!(reopened.db.settings.launch_delay, 2300);
    assert_eq!(reopened.db.settings.game_exe, exe.to_string_lossy());
    assert!(crate::portable::loader_ready(&reopened.db.settings));
    assert_eq!(
        fs::read_to_string(&ini).unwrap(),
        format!(
            "[Other]\r\ntarget = keep\r\n[Loader]\r\ntarget = {}\r\n; custom\r\n",
            exe.display()
        )
    );
    assert_eq!(
        fs::read_to_string(runtime.join("Mods/custom.ini")).unwrap(),
        "untouched"
    );
    let source = fixture.0.join("Costume");
    fs::create_dir(&source).unwrap();
    fs::write(source.join("mod.ini"), "fixture").unwrap();
    mods::import(&mut reopened, &source, "characters", "Test").unwrap();
    let id = reopened.db.mods()[0].item.id.clone();
    mods::toggle(&mut reopened, &id, true).unwrap();
    let moved = fixture.0.join("Di chuyển").join("HoYoData");
    fs::create_dir(moved.parent().unwrap()).unwrap();
    fs::rename(root, &moved).unwrap();
    let mut relocated = Store::new(moved.clone());
    crate::portable::initialize(&mut relocated, &fixture.0).unwrap();
    assert_eq!(
        relocated.db.settings.data_path,
        moved.join("Data Mods").to_string_lossy()
    );
    assert_eq!(
        PathBuf::from(&relocated.db.settings.mods_path),
        moved.join("3DMigoto/Mods")
    );
    assert!(crate::portable::loader_ready(&relocated.db.settings));
    mods::reconcile(&mut relocated.db);
    assert!(relocated.db.find(&id).unwrap().item.enabled);
    assert!(moved
        .join("3DMigoto/Mods")
        .join(&id)
        .join("mod.ini")
        .is_file());
    mods::toggle(&mut relocated, &id, false).unwrap();
}

struct Fixture(PathBuf);
impl Fixture {
    fn new() -> Self {
        let path = std::env::temp_dir().join(format!("hoyo-rust-test-{}", store::id()));
        fs::create_dir(&path).unwrap();
        Self(path)
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        // This directory is created uniquely by the test. Junctions are removed
        // explicitly before cleanup, even if a previous assertion failed.
        let mods_dir = self.0.join("Mods");
        if let Ok(entries) = fs::read_dir(mods_dir) {
            for entry in entries.flatten() {
                if junction::exists(entry.path()).unwrap_or(false) {
                    let _ = junction::delete(entry.path());
                }
            }
        }
        let _ = fs::remove_dir_all(&self.0);
    }
}

#[test]
fn import_toggle_collection_fix_and_restore() {
    let fixture = Fixture::new();
    let data = fixture.0.join("Data Mods");
    let mods_path = fixture.0.join("Mods");
    let source = fixture.0.join("Test Outfit");
    fs::create_dir(&mods_path).unwrap();
    fs::create_dir(&source).unwrap();
    let original = "[TextureOverrideTest]\r\nps-t0 = ResourceTestNormalMap\r\nps-t1 = ResourceTestDiffuse\r\nps-t2 = ResourceTestLightMap\r\n";
    fs::write(source.join("test.ini"), original).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: data.to_string_lossy().into_owned(),
            mods_path: mods_path.to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();
    mods::import(&mut store, &source, "characters", "Test").unwrap();
    let item = store.db.mods().remove(0);
    let id = item.item.id.clone();
    let link = mods_path.join(&id);
    mods::toggle(&mut store, &id, true).unwrap();
    assert!(junction::exists(&link).unwrap());
    assert!(link.join("test.ini").is_file());
    mods::toggle(&mut store, &id, false).unwrap();
    assert!(!link.exists());
    assert!(PathBuf::from(&item.item.folder).join("test.ini").is_file());
    mods::save_collection(&mut store, "Test Collection", &[id.clone()]).unwrap();
    let collection = store.db.mod_folders[0]["id"].as_str().unwrap().to_owned();
    mods::apply_collection(&mut store, &collection, true).unwrap();
    assert!(link.exists());
    mods::apply_collection(&mut store, &collection, false).unwrap();
    let issues = fix::scan(&store, None);
    assert_eq!(issues.iter().filter(|i| i.fixable).count(), 1);
    let fixed_path = issues.iter().find(|i| i.fixable).unwrap().path.clone();
    assert_eq!(fix::apply(&mut store, vec![fixed_path.clone()]).unwrap(), 1);
    assert!(fs::read_to_string(&fixed_path)
        .unwrap()
        .contains(r"run = CommandList\global\ORFix\ORFix"));
    let history = store.db.fix_history[0]["id"].as_str().unwrap().to_owned();
    fix::undo(&mut store, &history).unwrap();
    assert_eq!(fs::read_to_string(&fixed_path).unwrap(), original);
    mods::trash(&mut store, &id).unwrap();
    assert!(store.db.mods().is_empty());
    let trash = store.db.trash[0]["id"].as_str().unwrap().to_owned();
    mods::restore(&mut store, &trash).unwrap();
    assert_eq!(store.db.mods().len(), 1);
    assert!(store.db.trash.is_empty());
    let reopened = Store::new(fixture.0.join("config"));
    assert_eq!(reopened.db.mods()[0].item.id, id);
}

#[test]
fn legacy_json_fields_survive_rust_save() {
    let fixture = Fixture::new();
    let path = fixture.0.join("datalauncher.json");
    fs::write(&path, serde_json::to_vec(&json!({
        "settings":{"dataPath":fixture.0,"legacyLayout":{"hero":1},"hoYoLabCheckIn":{"accounts":[{"id":"account","name":"Test account","cookie":"fixture-only"}]}},
        "characters":{},"legacyState":{"pinned":true}
    })).unwrap()).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store.load(path.clone()).unwrap();
    store.db.settings.theme = "dark".into();
    store.save().unwrap();
    let saved: Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
    assert_eq!(saved["settings"]["legacyLayout"]["hero"], 1);
    assert_eq!(saved["legacyState"]["pinned"], true);
    assert_eq!(
        saved["settings"]["hoYoLabCheckIn"]["accounts"][0]["cookie"],
        "fixture-only"
    );
    assert!(!store.snapshot().to_string().contains("fixture-only"));
}

#[test]
fn scan_skips_disabled_variants_and_keeps_real_missing_resources() {
    let fixture = Fixture::new();
    let source = fixture.0.join("Merged outfit");
    let variant = source.join("DisabledVariant");
    fs::create_dir_all(&variant).unwrap();
    let missing = "[ResourceTexture]\r\nfilename = absent.dds\r\n";
    fs::write(source.join("DISABLEDoriginal.ini"), missing).unwrap();
    fs::write(variant.join("original.ini"), missing).unwrap();
    fs::write(variant.join("empty.dds"), []).unwrap();
    fs::write(source.join("merged.ini"), missing).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: fixture.0.join("Data Mods").to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();
    mods::import(&mut store, &source, "characters", "Test").unwrap();
    let issues = fix::scan(&store, None);
    assert_eq!(issues.len(), 1);
    assert!(issues[0].path.ends_with("merged.ini"));
    assert!(issues[0].message.contains("absent.dds"));
    assert!(!issues[0].fixable);
    assert_eq!(
        fix::apply(&mut store, vec![issues[0].path.clone()]).unwrap(),
        0
    );
    assert_eq!(fs::read_to_string(&issues[0].path).unwrap(), missing);
}
