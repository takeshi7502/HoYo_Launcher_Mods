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

#[test]
fn fix_merged_mod_branches_and_slot_reordering() {
    let fixture = Fixture::new();
    let source = fixture.0.join("MergedGreen");
    fs::create_dir(&source).unwrap();
    let original = concat!(
        "[TextureOverrideHeroBody]\r\n",
        "hash = 12345678\r\n",
        "if $swapvar == 0\r\n",
        "    ps-t0 = ResourceHeroBodyDiffuse\r\n",
        "    ps-t1 = ResourceHeroBodyLightMap\r\n",
        "    ps-t2 = ResourceHeroBodyNormalMap\r\n",
        "else if $swapvar == 1\r\n",
        "    ps-t0 = ResourceHeroDressLightMap\r\n",
        "    ps-t1 = ResourceHeroDressDiffuse\r\n",
        "endif\r\n",
    );
    fs::write(source.join("merged.ini"), original).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: fixture.0.join("Data Mods").to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();
    mods::import(&mut store, &source, "characters", "Hero").unwrap();

    let issues = fix::scan(&store, None);
    let fixable: Vec<_> = issues.iter().filter(|i| i.fixable).collect();
    assert_eq!(fixable.len(), 2);
    let ini_path = fixable[0].path.clone();

    assert_eq!(fix::apply(&mut store, vec![ini_path.clone()]).unwrap(), 1);
    let after = fs::read_to_string(&ini_path).unwrap();
    let expected = concat!(
        "[TextureOverrideHeroBody]\r\n",
        "hash = 12345678\r\n",
        "if $swapvar == 0\r\n",
        "    ps-t0 = ResourceHeroBodyNormalMap\r\n",
        "    ps-t1 = ResourceHeroBodyDiffuse\r\n",
        "    ps-t2 = ResourceHeroBodyLightMap\r\n",
        "    run = CommandList\\global\\ORFix\\ORFix\r\n",
        "else if $swapvar == 1\r\n",
        "    ps-t0 = ResourceHeroDressDiffuse\r\n",
        "    ps-t1 = ResourceHeroDressLightMap\r\n",
        "    run = CommandList\\global\\ORFix\\NNFix\r\n",
        "endif\r\n",
    );
    assert_eq!(after, expected);
    assert!(fix::scan(&store, None).is_empty());

    let history = store.db.fix_history[0]["id"].as_str().unwrap().to_owned();
    fix::undo(&mut store, &history).unwrap();
    assert_eq!(fs::read_to_string(&ini_path).unwrap(), original);
}

#[test]
fn fix_wrong_orfix_nnfix_and_four_slot_nnfix() {
    let fixture = Fixture::new();
    let source = fixture.0.join("WrongFix");
    fs::create_dir(&source).unwrap();
    let original = concat!(
        "[TextureOverrideHead]\n",
        "hash = aabbccdd\n",
        "ps-t0 = ResourceHeadDiffuse\n",
        "ps-t1 = ResourceHeadLightMap\n",
        "run = CommandList\\global\\ORFix\\ORFix\n",
        "\n",
        "[TextureOverrideBody]\n",
        "hash = 11223344\n",
        "ps-t0 = ResourceBodyNormalMap\n",
        "ps-t1 = ResourceBodyDiffuse\n",
        "ps-t2 = ResourceBodyLightMap\n",
        "run = CommandList\\global\\ORFix\\NNFix\n",
        "\n",
        "[TextureOverrideDress]\n",
        "hash = 55667788\n",
        "ps-t0 = ResourceDressDiffuse\n",
        "ps-t1 = ResourceDressLightMap\n",
        "ps-t2 = ResourceDressMetalMap\n",
        "ps-t3 = ResourceDressShadowRamp\n",
    );
    fs::write(source.join("mod.ini"), original).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: fixture.0.join("Data Mods").to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();
    mods::import(&mut store, &source, "characters", "Hero").unwrap();

    let issues = fix::scan(&store, None);
    assert_eq!(issues.iter().filter(|i| i.fixable).count(), 3);
    let ini_path = issues[0].path.clone();
    assert_eq!(fix::apply(&mut store, vec![ini_path.clone()]).unwrap(), 1);
    let after = fs::read_to_string(&ini_path).unwrap();
    assert!(after.contains("ResourceHeadLightMap\nrun = CommandList\\global\\ORFix\\NNFix\n"));
    assert!(after.contains("ResourceBodyLightMap\nrun = CommandList\\global\\ORFix\\ORFix\n"));
    assert!(after.contains("ResourceDressShadowRamp\nrun = CommandList\\global\\ORFix\\NNFix\n"));
    assert!(fix::scan(&store, None).is_empty());
}

#[test]
fn fix_call_guard_safe002_and_excluded_sections() {
    let fixture = Fixture::new();
    let source = fixture.0.join("GuardedMod");
    fs::create_dir(&source).unwrap();
    let original = concat!(
        "[TextureOverrideHeroBody]\n",
        "hash = 11112222\n",
        "run = CommandListHeroBody\n",
        "run = CommandList\\global\\ORFix\\ORFix\n",
        "\n",
        "[CommandListHeroBody]\n",
        "ps-t0 = ResourceHeroBodyNormalMap\n",
        "ps-t1 = ResourceHeroBodyDiffuse\n",
        "ps-t2 = ResourceHeroBodyLightMap\n",
        "\n",
        "[TextureOverrideHeroWeapon]\n",
        "hash = 33334444\n",
        "ps-t0 = ResourceWeaponDiffuse\n",
        "ps-t1 = ResourceWeaponLightMap\n",
        "\n",
        "[ShaderRegexCharReflection]\n",
        "ps-t0 = ResourceLegacy\n",
    );
    fs::write(source.join("mod.ini"), original).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: fixture.0.join("Data Mods").to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();
    mods::import(&mut store, &source, "characters", "Hero").unwrap();

    let issues = fix::scan(&store, None);
    assert_eq!(issues.iter().filter(|i| i.fixable).count(), 0);
    assert_eq!(issues.len(), 1);
    assert!(issues[0].message.contains("ShaderRegexCharReflection"));
}

#[test]
fn fix_face_opt_in_and_texfx_transparency() {
    let fixture = Fixture::new();
    let mods_path = fixture.0.join("Mods");
    fs::create_dir(&mods_path).unwrap();
    fs::write(
        mods_path.join("TexFx.ini"),
        "[CommandList\\TexFx\\Transparency.1]\n",
    )
    .unwrap();
    let source = fixture.0.join("FaceTexFx");
    fs::create_dir(&source).unwrap();
    let original = concat!(
        "[TextureOverrideHeroFaceHeadDiffuse]\n",
        "hash = aaaa1111\n",
        "ps-t0 = ResourceHeroFaceHeadDiffuse\n",
        "\n",
        "[TextureOverrideHeroDress]\n",
        "hash = bbbb2222\n",
        "ps-t0 = ResourceHeroDressDiffuse\n",
        "ps-t1 = ResourceHeroDressLightMap\n",
        "ps-t69 = ResourceHeroDressTexFx\n",
    );
    fs::write(source.join("mod.ini"), original).unwrap();
    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: fixture.0.join("Data Mods").to_string_lossy().into_owned(),
            mods_path: mods_path.to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();
    mods::import(&mut store, &source, "characters", "Hero").unwrap();

    // Default scan (face_fix = false): Face is warning-only, Dress gets NNFix + TexFx.
    let issues_default = fix::scan_with_options(&store, None, fix::FixOptions { face_fix: false });
    assert!(issues_default
        .iter()
        .any(|i| !i.fixable && i.message.contains("Face Fix")));
    let ini_path = issues_default[0].path.clone();
    assert_eq!(
        fix::apply_with_options(
            &mut store,
            vec![ini_path.clone()],
            fix::FixOptions { face_fix: false }
        )
        .unwrap(),
        1
    );
    let after_default = fs::read_to_string(&ini_path).unwrap();
    assert!(after_default.contains("ps-t0 = ResourceHeroFaceHeadDiffuse"));
    assert!(after_default.contains("run = CommandList\\TexFx\\Transparency.1"));
    assert!(after_default.contains("run = CommandList\\global\\ORFix\\NNFix"));

    // Opt-in scan (face_fix = true): converts Face ps-t0 -> this.
    let issues_face = fix::scan_with_options(&store, None, fix::FixOptions { face_fix: true });
    assert_eq!(issues_face.iter().filter(|i| i.fixable).count(), 1);
    assert_eq!(
        fix::apply_with_options(
            &mut store,
            vec![ini_path.clone()],
            fix::FixOptions { face_fix: true }
        )
        .unwrap(),
        1
    );
    let after_face = fs::read_to_string(&ini_path).unwrap();
    assert!(after_face.contains("this = ResourceHeroFaceHeadDiffuse"));
    assert!(!after_face.contains("ps-t0 = ResourceHeroFaceHeadDiffuse"));
    assert!(fix::scan_with_options(&store, None, fix::FixOptions { face_fix: true }).is_empty());
}

#[test]
fn orfix_status_version_validation_and_duplicates() {
    let fixture = Fixture::new();
    let mods_path = fixture.0.join("Mods");
    let sub = mods_path.join("SomeMod");
    let disabled = mods_path.join("DISABLED_Old");
    fs::create_dir_all(&sub).unwrap();
    fs::create_dir_all(&disabled).unwrap();

    let mut valid_orfix = String::from(
        "namespace = global\\ORFix\n; ORFix.ini Version 0.9.21\n[CommandListORFix]\n[CommandListNNFix]\n",
    );
    valid_orfix.push_str(&"; padding\n".repeat(120));
    let valid_api =
        "[CommandListSetTextures]\n; api padding padding padding padding padding padding\n";

    assert!(fix::validate_orfix_bytes(valid_orfix.as_bytes()).is_ok());
    assert!(fix::validate_orfix_bytes(b"too short").is_err());
    assert!(fix::validate_orfix_api_bytes(valid_api.as_bytes()).is_ok());
    assert!(fix::validate_orfix_api_bytes(b"bad").is_err());

    fs::write(mods_path.join("ORFix.ini"), &valid_orfix).unwrap();
    fs::write(mods_path.join("ORFixAPI.ini"), valid_api).unwrap();
    fs::write(sub.join("ORFix.ini"), &valid_orfix).unwrap();
    fs::write(disabled.join("ORFix.ini"), &valid_orfix).unwrap();

    let mut store = Store::new(fixture.0.join("config"));
    store
        .create(Settings {
            data_path: fixture.0.join("Data Mods").to_string_lossy().into_owned(),
            mods_path: mods_path.to_string_lossy().into_owned(),
            ..Default::default()
        })
        .unwrap();

    let status = fix::orfix_status(&store);
    assert!(status.mods_path_ready);
    assert!(status.orfix_exists);
    assert!(status.orfix_api_exists);
    assert_eq!(status.version.as_deref(), Some("0.9.21"));
    assert_eq!(status.duplicates.len(), 1);
    assert!(status.duplicates[0].ends_with("ORFix.ini"));
}
