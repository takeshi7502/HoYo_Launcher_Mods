use crate::store::{self, Result, Store};
use encoding_rs::WINDOWS_1252;
use regex::Regex;
use serde::{Deserialize, Serialize};
use serde_json::json;
use std::{
    collections::{BTreeSet, HashMap, HashSet},
    fs,
    path::{Path, PathBuf},
    sync::OnceLock,
    time::Duration,
};
use walkdir::WalkDir;

const ORFIX_RUN: &str = r"CommandList\global\ORFix\ORFix";
const NNFIX_RUN: &str = r"CommandList\global\ORFix\NNFix";
const GIMI_RUN: &str = r"CommandList\GIMI\SetTextures";
const ORFIX_URL: &str =
    "https://raw.githubusercontent.com/leotorrez/LeoTools/main/releases/ORFix.ini";
const ORFIX_API_URL: &str =
    "https://raw.githubusercontent.com/leotorrez/LeoTools/main/releases/ORFixAPI.ini";

#[derive(Clone, Copy, Default, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct FixOptions {
    pub face_fix: bool,
}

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

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OrFixStatus {
    pub mods_path_ready: bool,
    pub orfix_exists: bool,
    pub orfix_api_exists: bool,
    pub version: Option<String>,
    pub duplicates: Vec<String>,
    pub texfx_target: Option<String>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OrFixUpdateResult {
    pub updated: bool,
    pub message: String,
    pub status: OrFixStatus,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
enum TexKind {
    NormalMap,
    Diffuse,
    LightMap,
    MetalMap,
    ShadowRamp,
    Other,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum FlowKind {
    None,
    If,
    ElseIf,
    Else,
    EndIf,
}

#[derive(Clone)]
struct SlotLine {
    index: usize,
    indent: String,
    sep: String,
    value: String,
    kind: TexKind,
    slot_num: u32,
    commented: bool,
}

#[derive(Clone)]
struct SubBlock {
    start: usize,
    end: usize,
    slots: Vec<SlotLine>,
}

#[derive(Clone)]
struct SectionSpan {
    name: String,
    key: String,
    start: usize,
    end: usize,
}

struct PlannedIssue {
    line: usize,
    severity: &'static str,
    message: String,
    fixable: bool,
}

struct IniPlan {
    new_lines: Vec<String>,
    issues: Vec<PlannedIssue>,
    changed: bool,
}

struct Regexes {
    section: Regex,
    ps_t: Regex,
    commented_ps_t: Regex,
    run: Regex,
    draw: Regex,
    filename: Regex,
    hash: Regex,
    ps_t0: Regex,
    ps_t69: Regex,
    this_assign: Regex,
    this_value: Regex,
    gimi_ref: Regex,
    texfx_section: Regex,
    variant_suffix: Regex,
    normal_kind: Regex,
    light_kind: Regex,
    diffuse_kind: Regex,
    metal_kind: Regex,
    shadow_kind: Regex,
}

fn rx() -> &'static Regexes {
    static RX: OnceLock<Regexes> = OnceLock::new();
    RX.get_or_init(|| Regexes {
        section: Regex::new(r"^[ \t]*\[(?P<name>[^\]]+)\][ \t]*$").unwrap(),
        ps_t: Regex::new(
            r"(?i)^(?P<indent>[ \t]*)ps-t(?P<num>\d+)(?P<sep>[ \t]*=[ \t]*)(?P<val>[^;#]+)",
        )
        .unwrap(),
        commented_ps_t: Regex::new(
            r"(?i)^(?P<indent>[ \t]*);+[ \t]*ps-t(?P<num>\d+)(?P<sep>[ \t]*=[ \t]*)(?P<val>[^;#]+)",
        )
        .unwrap(),
        run: Regex::new(
            r"(?i)^(?P<indent>[ \t]*)(?P<phase>(?:pre|post)[ \t]+)?run[ \t]*=[ \t]*(?P<val>[^;#]+)",
        )
        .unwrap(),
        draw: Regex::new(r"(?i)^[ \t]*(draw|drawindexed)\b").unwrap(),
        filename: Regex::new(r"(?i)^[ \t]*filename[ \t]*=[ \t]*(?P<val>[^;#]+)").unwrap(),
        hash: Regex::new(r"(?i)^[ \t]*hash[ \t]*=[ \t]*(?P<val>[^;#]+)").unwrap(),
        ps_t0: Regex::new(r"(?i)^(?P<indent>[ \t]*)ps-t0[ \t]*=[ \t]*(?P<val>[^;#]+)").unwrap(),
        ps_t69: Regex::new(r"(?i)^(?P<indent>[ \t]*)ps-t69[ \t]*=[ \t]*(?P<val>[^;#]+)").unwrap(),
        this_assign: Regex::new(r"(?i)^[ \t]*this[ \t]*=").unwrap(),
        this_value: Regex::new(r"(?i)^[ \t]*this[ \t]*=[ \t]*(?P<val>[^;#]+)").unwrap(),
        gimi_ref: Regex::new(r"(?i)^[ \t]*Resource\\GIMI\\[A-Za-z0-9_]+[ \t]*=[ \t]*ref[ \t]+")
            .unwrap(),
        texfx_section: Regex::new(r"(?i)(?:^|\\)TexFx\\Transparency(?:\.[0-9]+)?$").unwrap(),
        variant_suffix: Regex::new(r"(?:[._\-]?\d+)+$").unwrap(),
        normal_kind: Regex::new(r"(?i)NormalMap[A-Za-z0-9_]{0,3}$").unwrap(),
        light_kind: Regex::new(r"(?i)LightMap[A-Za-z0-9_]{0,3}$").unwrap(),
        diffuse_kind: Regex::new(r"(?i)Diffuse[A-Za-z0-9_]{0,3}$").unwrap(),
        metal_kind: Regex::new(r"(?i)MetalMap[A-Za-z0-9_]{0,3}$").unwrap(),
        shadow_kind: Regex::new(r"(?i)ShadowRamp[A-Za-z0-9_]{0,3}$").unwrap(),
    })
}

fn decode(bytes: &[u8]) -> Option<(String, bool)> {
    let bom = bytes.starts_with(&[0xef, 0xbb, 0xbf]);
    let payload = if bom { &bytes[3..] } else { bytes };
    String::from_utf8(payload.to_vec()).ok().map(|s| (s, bom))
}

fn decode_lossy(bytes: &[u8]) -> String {
    decode(bytes)
        .map(|(s, _)| s)
        .unwrap_or_else(|| WINDOWS_1252.decode(bytes).0.into_owned())
}

fn is_disabled_name(name: &str) -> bool {
    name.to_ascii_lowercase().starts_with("disabled")
}

fn is_library_ini(path: &Path) -> bool {
    let name = path
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    matches!(
        name.as_str(),
        "orfix.ini" | "orfixapi.ini" | "texfx.ini" | "desktop.ini"
    )
}

fn indent_of(line: &str) -> &str {
    let len = line
        .bytes()
        .take_while(|b| *b == b' ' || *b == b'\t')
        .count();
    &line[..len]
}

fn is_blank(line: &str) -> bool {
    line.trim().is_empty()
}

fn is_comment(line: &str) -> bool {
    line.trim_start().starts_with(';')
}

fn classify_flow(line: &str) -> FlowKind {
    let s = line.trim();
    if s.is_empty() {
        return FlowKind::None;
    }
    let lower = s.to_ascii_lowercase();
    let starts_kw = |kw: &str| {
        lower.starts_with(kw)
            && (lower.len() == kw.len()
                || lower[kw.len()..]
                    .chars()
                    .next()
                    .is_some_and(char::is_whitespace))
    };
    if starts_kw("if") {
        FlowKind::If
    } else if starts_kw("else if") || starts_kw("elif") {
        FlowKind::ElseIf
    } else if lower == "else" {
        FlowKind::Else
    } else if lower == "endif" {
        FlowKind::EndIf
    } else {
        FlowKind::None
    }
}

fn clean_resource_val(raw: &str) -> String {
    let mut s = raw.split(';').next().unwrap_or("").trim();
    for prefix in ["ref ", "copy "] {
        if s.len() > prefix.len() && s[..prefix.len()].eq_ignore_ascii_case(prefix) {
            s = s[prefix.len()..].trim_start();
        }
    }
    if s.len() >= 11 && s[s.len() - 11..].eq_ignore_ascii_case("unless_null") {
        s = s[..s.len() - 11].trim_end();
    }
    s.to_owned()
}

fn last_name_part(val: &str) -> &str {
    let trimmed = val.split(';').next().unwrap_or("").trim();
    trimmed.rsplit('\\').next().unwrap_or(trimmed).trim()
}

fn classify_kind(val: &str) -> TexKind {
    let cleaned = clean_resource_val(val);
    let leaf = last_name_part(&cleaned);
    let r = rx();
    let base = r.variant_suffix.replace(leaf, "");
    if r.normal_kind.is_match(&base) {
        TexKind::NormalMap
    } else if r.light_kind.is_match(&base) {
        TexKind::LightMap
    } else if r.diffuse_kind.is_match(&base) {
        TexKind::Diffuse
    } else if r.metal_kind.is_match(&base) {
        TexKind::MetalMap
    } else if r.shadow_kind.is_match(&base) {
        TexKind::ShadowRamp
    } else {
        TexKind::Other
    }
}

fn strip_kind_stem<'a>(val: &'a str, suffix: &str) -> Option<String> {
    let cleaned = clean_resource_val(val);
    let lower = cleaned.to_ascii_lowercase();
    if lower.ends_with(suffix) {
        Some(lower[..lower.len() - suffix.len()].to_owned())
    } else {
        None
    }
}

fn is_face_diffuse(val: &str) -> bool {
    let name = last_name_part(&clean_resource_val(val)).to_ascii_lowercase();
    if name.is_empty() || name.contains("normal") || name.contains("lightmap") {
        return false;
    }
    name.contains("face") && name.contains("diffuse")
}

fn split_pascal_tokens(name: &str) -> Vec<String> {
    let mut tokens = Vec::new();
    let mut current = String::new();
    let mut prev_upper = false;
    for ch in name.chars() {
        if !ch.is_ascii_alphanumeric() {
            if !current.is_empty() {
                tokens.push(std::mem::take(&mut current).to_ascii_lowercase());
            }
            prev_upper = false;
            continue;
        }
        let is_upper = ch.is_ascii_uppercase();
        if is_upper && !current.is_empty() && !prev_upper {
            tokens.push(std::mem::take(&mut current).to_ascii_lowercase());
        }
        current.push(ch);
        prev_upper = is_upper;
    }
    if !current.is_empty() {
        tokens.push(current.to_ascii_lowercase());
    }
    tokens
}

fn is_excluded_section(name: &str) -> bool {
    let tokens = split_pascal_tokens(name);
    tokens.iter().any(|t| {
        matches!(
            t.as_str(),
            "face"
                | "weapon"
                | "gun"
                | "sword"
                | "icon"
                | "outline"
                | "shadow"
                | "particle"
                | "weaponfx"
        )
    })
}

fn run_value(line: &str) -> Option<String> {
    rx().run.captures(line).map(|c| c["val"].trim().to_owned())
}

fn is_orfix_family(target: &str) -> bool {
    target.to_ascii_lowercase().contains(r"\global\orfix\")
}

fn is_gimi_run(target: &str) -> bool {
    target.eq_ignore_ascii_case(GIMI_RUN)
        || target.to_ascii_lowercase().contains(r"\gimi\settextures")
}

fn is_texfx_run(target: &str) -> bool {
    let lower = target.to_ascii_lowercase();
    lower.contains(r"commandlist\texfx\") || lower.contains(r"commandlist\global\texfx\")
}

fn parse_sections(lines: &[String]) -> Vec<SectionSpan> {
    let r = rx();
    let mut result = Vec::new();
    let mut current: Option<(String, usize)> = None;
    for (i, line) in lines.iter().enumerate() {
        if let Some(c) = r.section.captures(line) {
            if let Some((name, start)) = current.take() {
                let key = name.to_ascii_lowercase();
                result.push(SectionSpan {
                    name,
                    key,
                    start,
                    end: i,
                });
            }
            current = Some((c["name"].trim().to_owned(), i));
        }
    }
    if let Some((name, start)) = current {
        let key = name.to_ascii_lowercase();
        result.push(SectionSpan {
            name,
            key,
            start,
            end: lines.len(),
        });
    }
    result
}

fn collect_resource_files(lines: &[String], sections: &[SectionSpan]) -> HashMap<String, String> {
    let r = rx();
    let mut map = HashMap::new();
    for sec in sections {
        for line in &lines[sec.start + 1..sec.end] {
            if let Some(c) = r.filename.captures(line) {
                let val = c["val"].trim().trim_matches('"').to_owned();
                if !val.is_empty() {
                    map.insert(sec.key.clone(), val);
                    break;
                }
            }
        }
    }
    map
}

fn section_overrides_face_diffuse(lines: &[String], sec: &SectionSpan) -> bool {
    let r = rx();
    for line in &lines[sec.start + 1..sec.end] {
        if let Some(c) = r.this_value.captures(line) {
            if is_face_diffuse(&c["val"]) {
                return true;
            }
        }
        if let Some(c) = r.ps_t0.captures(line) {
            if is_face_diffuse(&c["val"]) {
                return true;
            }
        }
    }
    false
}

fn compute_branch_keys(lines: &[String], start: usize, end: usize) -> HashMap<usize, String> {
    let mut result = HashMap::new();
    let mut stack: Vec<usize> = Vec::new();
    for (idx, line) in lines.iter().enumerate().take(end).skip(start) {
        let key = stack
            .iter()
            .map(usize::to_string)
            .collect::<Vec<_>>()
            .join(",");
        result.insert(idx, key);
        match classify_flow(line) {
            FlowKind::If => stack.push(0),
            FlowKind::ElseIf | FlowKind::Else => {
                if let Some(last) = stack.last_mut() {
                    *last += 1;
                }
            }
            FlowKind::EndIf => {
                stack.pop();
            }
            FlowKind::None => {}
        }
    }
    result
}

/// SAFE-002: Cross-section Fix conflict guard.
struct CallGuard {
    edges: HashMap<String, HashSet<String>>,
    parents: HashMap<String, HashSet<String>>,
    fixes: HashMap<String, Vec<(usize, String)>>,
    calls: HashMap<String, Vec<(usize, String)>>,
    sections_by_key: HashMap<String, SectionSpan>,
}

enum GuardVerdict {
    Allow,
    AlreadyCovered,
    Ambiguous(String),
}

impl CallGuard {
    fn new(lines: &[String], sections: &[SectionSpan]) -> Self {
        let mut edges: HashMap<String, HashSet<String>> = HashMap::new();
        let mut parents: HashMap<String, HashSet<String>> = HashMap::new();
        let mut fixes: HashMap<String, Vec<(usize, String)>> = HashMap::new();
        let mut calls: HashMap<String, Vec<(usize, String)>> = HashMap::new();
        let mut sections_by_key = HashMap::new();
        for s in sections {
            sections_by_key.insert(s.key.clone(), s.clone());
        }
        for s in sections {
            for (idx, line) in lines.iter().enumerate().take(s.end).skip(s.start + 1) {
                if is_blank(line) || is_comment(line) {
                    continue;
                }
                let Some(target) = run_value(line) else {
                    continue;
                };
                let tkey = target.to_ascii_lowercase();
                calls
                    .entry(s.key.clone())
                    .or_default()
                    .push((idx, tkey.clone()));
                if is_orfix_family(&target) {
                    fixes.entry(s.key.clone()).or_default().push((idx, tkey));
                } else if sections_by_key.contains_key(&tkey)
                    && (tkey.starts_with("commandlist") || tkey.starts_with("customshader"))
                {
                    edges.entry(s.key.clone()).or_default().insert(tkey.clone());
                    parents.entry(tkey).or_default().insert(s.key.clone());
                }
            }
        }
        Self {
            edges,
            parents,
            fixes,
            calls,
            sections_by_key,
        }
    }

    fn closure(start: &[String], graph: &HashMap<String, HashSet<String>>) -> HashSet<String> {
        let mut seen = HashSet::new();
        let mut todo: Vec<String> = start.to_vec();
        while let Some(node) = todo.pop() {
            if seen.insert(node.clone()) {
                if let Some(nexts) = graph.get(&node) {
                    for n in nexts {
                        todo.push(n.clone());
                    }
                }
            }
        }
        seen
    }

    fn check(&self, lines: &[String], sec: &SectionSpan, required_target: &str) -> GuardVerdict {
        let ancestors = Self::closure(&[sec.key.clone()], &self.parents);
        let anc_vec: Vec<String> = ancestors.iter().cloned().collect();
        let related = Self::closure(&anc_vec, &self.edges);
        let conflicts: Vec<String> = related
            .iter()
            .filter(|k| *k != &sec.key && self.fixes.get(*k).is_some_and(|f| !f.is_empty()))
            .cloned()
            .collect();
        if conflicts.is_empty() {
            return GuardVerdict::Allow;
        }

        // Check simple straight-line caller pattern: direct parent TextureOverride calls
        // `run = CommandListX` immediately followed by `run = CommandList\global\ORFix\<same>`.
        let direct = self.parents.get(&sec.key).cloned().unwrap_or_default();
        let conflict_set: HashSet<String> = conflicts.iter().cloned().collect();
        let mut anc_expected = direct.clone();
        anc_expected.insert(sec.key.clone());
        let child_has_calls = self.calls.get(&sec.key).is_some_and(|c| !c.is_empty());
        let child_has_draw = lines[sec.start + 1..sec.end]
            .iter()
            .any(|l| !is_comment(l) && rx().draw.is_match(l));

        let mut simple = !direct.is_empty()
            && ancestors == anc_expected
            && conflict_set == direct
            && !child_has_calls
            && !child_has_draw;

        if simple {
            let req_lower = required_target.to_ascii_lowercase();
            for pname in &direct {
                let Some(parent) = self.sections_by_key.get(pname) else {
                    simple = false;
                    break;
                };
                if !parent.key.starts_with("textureoverride") {
                    simple = false;
                    break;
                }
                let active: Vec<&str> = lines[parent.start + 1..parent.end]
                    .iter()
                    .map(String::as_str)
                    .filter(|l| !is_blank(l) && !is_comment(l))
                    .collect();
                if active.iter().any(|l| classify_flow(l) != FlowKind::None) {
                    simple = false;
                    break;
                }
                let positions: Vec<usize> = active
                    .iter()
                    .enumerate()
                    .filter_map(|(pos, l)| {
                        run_value(l)
                            .filter(|v| v.eq_ignore_ascii_case(&sec.key))
                            .map(|_| pos)
                    })
                    .collect();
                if positions.len() != 1
                    || self.calls.get(pname).map_or(0, Vec::len) != 2
                    || self.fixes.get(pname).map_or(0, Vec::len) != 1
                {
                    simple = false;
                    break;
                }
                let next_pos = positions[0] + 1;
                let next_matches = active
                    .get(next_pos)
                    .and_then(|l| run_value(l))
                    .is_some_and(|v| v.to_ascii_lowercase() == req_lower);
                let later_pst = active
                    .get(next_pos + 1..)
                    .unwrap_or(&[])
                    .iter()
                    .any(|l| rx().ps_t.is_match(l));
                if !next_matches || later_pst {
                    simple = false;
                    break;
                }
            }
        }

        if simple {
            GuardVerdict::AlreadyCovered
        } else {
            let names: Vec<String> = conflicts
                .iter()
                .filter_map(|k| self.sections_by_key.get(k).map(|s| format!("[{}]", s.name)))
                .collect();
            GuardVerdict::Ambiguous(format!(
                "[{}] chuỗi gọi liên kết đã có ORFix/NNFix tại {} — bỏ qua tự chèn để tránh chồng lặp",
                sec.name,
                names.join(", ")
            ))
        }
    }
}

fn collect_sub_blocks(lines: &[String], sec: &SectionSpan) -> Vec<SubBlock> {
    let r = rx();
    let mut blocks = Vec::new();
    let mut i = sec.start + 1;
    while i < sec.end {
        let is_slot_start = r.ps_t.is_match(&lines[i]) || r.commented_ps_t.is_match(&lines[i]);
        if !is_slot_start {
            i += 1;
            continue;
        }
        let mut slots = Vec::new();
        let mut last_slot = i;
        let mut k = i;
        while k < sec.end {
            if let Some(c) = r.ps_t.captures(&lines[k]) {
                let val = c["val"].trim().to_owned();
                let num = c["num"].parse::<u32>().unwrap_or(u32::MAX);
                let kind = classify_kind(&val);
                // If ps-t0 restarts a new material binding group inside the same contiguous block, split here.
                if num == 0 && slots.iter().any(|s: &SlotLine| !s.commented) {
                    break;
                }
                slots.push(SlotLine {
                    index: k,
                    indent: c["indent"].to_owned(),
                    sep: c["sep"].to_owned(),
                    value: val,
                    kind,
                    slot_num: num,
                    commented: false,
                });
                last_slot = k;
                k += 1;
                continue;
            }
            if let Some(c) = r.commented_ps_t.captures(&lines[k]) {
                let val = c["val"].trim().to_owned();
                let num = c["num"].parse::<u32>().unwrap_or(u32::MAX);
                let kind = classify_kind(&val);
                if num <= 2 && matches!(kind, TexKind::NormalMap | TexKind::Diffuse) {
                    slots.push(SlotLine {
                        index: k,
                        indent: c["indent"].to_owned(),
                        sep: c["sep"].to_owned(),
                        value: val,
                        kind,
                        slot_num: num,
                        commented: true,
                    });
                    last_slot = k;
                    k += 1;
                    continue;
                }
            }
            if is_blank(&lines[k]) || is_comment(&lines[k]) {
                k += 1;
                continue;
            }
            break;
        }
        if slots.iter().any(|s| !s.commented) {
            let start = slots[0].index;
            let end = last_slot + 1;
            // Split if duplicate non-Other active kinds exist across blank/comment gap.
            let mut counts: HashMap<TexKind, usize> = HashMap::new();
            for s in &slots {
                if !s.commented && s.kind != TexKind::Other {
                    *counts.entry(s.kind).or_insert(0) += 1;
                }
            }
            if counts.values().any(|&c| c > 1) {
                let mut cur: Vec<SlotLine> = Vec::new();
                for s in slots {
                    if let Some(prev) = cur.last() {
                        if s.index != prev.index + 1 {
                            if cur.iter().any(|x| !x.commented) {
                                let st = cur[0].index;
                                let en = cur.last().unwrap().index + 1;
                                blocks.push(SubBlock {
                                    start: st,
                                    end: en,
                                    slots: std::mem::take(&mut cur),
                                });
                            } else {
                                cur.clear();
                            }
                        }
                    }
                    cur.push(s);
                }
                if cur.iter().any(|x| !x.commented) {
                    let st = cur[0].index;
                    let en = cur.last().unwrap().index + 1;
                    blocks.push(SubBlock {
                        start: st,
                        end: en,
                        slots: cur,
                    });
                }
            } else {
                blocks.push(SubBlock { start, end, slots });
            }
        }
        i = last_slot + 1;
    }
    blocks
}

struct RunScan {
    shared_after_endif: bool,
    run_group: Vec<usize>,
}

fn scan_for_run(lines: &[String], block_end: usize, sec_end: usize) -> RunScan {
    let r = rx();
    let mut rel_depth: i32 = 0;
    let mut branch_changed = false;
    let mut exited = false;
    let mut nested_run_idx: Option<usize> = None;
    let mut covered_idx: Option<usize> = None;
    let mut covered_after_endif = false;

    let mut j = block_end;
    while j < sec_end {
        let line = &lines[j];
        if is_blank(line) || is_comment(line) {
            j += 1;
            continue;
        }
        match classify_flow(line) {
            FlowKind::If => {
                rel_depth += 1;
                j += 1;
                continue;
            }
            FlowKind::ElseIf | FlowKind::Else => {
                if rel_depth == 0 && !exited {
                    branch_changed = true;
                }
                j += 1;
                continue;
            }
            FlowKind::EndIf => {
                if rel_depth == 0 {
                    exited = true;
                } else {
                    rel_depth -= 1;
                }
                j += 1;
                continue;
            }
            FlowKind::None => {}
        }
        if run_value(line).is_some() {
            if exited || (!branch_changed && rel_depth == 0) {
                covered_idx = Some(j);
                covered_after_endif = exited;
                break;
            }
            if !branch_changed && rel_depth > 0 && nested_run_idx.is_none() {
                nested_run_idx = Some(j);
            }
            j += 1;
            continue;
        }
        if rel_depth == 0
            && !branch_changed
            && !exited
            && (r.draw.is_match(line) || r.ps_t.is_match(line) || r.gimi_ref.is_match(line))
        {
            break;
        }
        j += 1;
    }

    let anchor = covered_idx.or(nested_run_idx);
    let mut run_group = Vec::new();
    if let Some(first) = anchor {
        for (k, line) in lines.iter().enumerate().take(sec_end).skip(first) {
            if is_blank(line) || is_comment(line) {
                continue;
            }
            if run_value(line).is_some() {
                run_group.push(k);
            } else {
                break;
            }
        }
    }
    RunScan {
        shared_after_endif: covered_after_endif,
        run_group,
    }
}

fn check_commented_restore(
    sub: &SubBlock,
    base_dir: Option<&Path>,
    resource_files: &HashMap<String, String>,
) -> Vec<usize> {
    // MAT-002: if ps-t2 = <stem>LightMap is live, restore commented ; ps-t0 = <stem>NormalMap
    // or ; ps-t1 = <stem>Diffuse when resource file exists on disk (or in resource table if no disk).
    let active_light: Vec<&SlotLine> = sub
        .slots
        .iter()
        .filter(|s| !s.commented && s.slot_num == 2 && s.kind == TexKind::LightMap)
        .collect();
    if active_light.len() != 1 {
        return Vec::new();
    }
    let Some(stem) = strip_kind_stem(&active_light[0].value, "lightmap") else {
        return Vec::new();
    };
    let resource_ok = |res_name: &str| {
        let key = clean_resource_val(res_name).to_ascii_lowercase();
        let Some(fname) = resource_files.get(&key) else {
            return false;
        };
        match base_dir {
            Some(dir) => dir
                .join(fname)
                .metadata()
                .is_ok_and(|m| m.is_file() && m.len() > 0),
            None => !fname.is_empty(),
        }
    };
    if !resource_ok(&active_light[0].value) {
        return Vec::new();
    }
    let mut restore_indices = Vec::new();
    for (slot_num, kind, suffix) in [
        (0u32, TexKind::NormalMap, "normalmap"),
        (1u32, TexKind::Diffuse, "diffuse"),
    ] {
        let has_live = sub
            .slots
            .iter()
            .any(|s| !s.commented && (s.slot_num == slot_num || s.kind == kind));
        if has_live {
            continue;
        }
        let candidates: Vec<&SlotLine> = sub
            .slots
            .iter()
            .filter(|s| s.commented && s.slot_num == slot_num && s.kind == kind)
            .collect();
        if candidates.len() == 1
            && strip_kind_stem(&candidates[0].value, suffix).as_deref() == Some(stem.as_str())
            && resource_ok(&candidates[0].value)
        {
            restore_indices.push(candidates[0].index);
        }
    }
    restore_indices
}

enum SlotRewrite {
    Ok { lines: Vec<String>, reordered: bool },
    Blocked(String),
}

fn build_slot_rewrite(
    orig_lines: &[String],
    sub: &SubBlock,
    active_slots: &[SlotLine],
    restore_indices: &[usize],
    desired: &[TexKind],
    sec: &SectionSpan,
    branch_keys: &HashMap<usize, String>,
) -> SlotRewrite {
    let mut core: Vec<&SlotLine> = Vec::new();
    let mut other: Vec<&SlotLine> = Vec::new();
    for s in active_slots {
        if s.kind == TexKind::Other {
            other.push(s);
        } else {
            core.push(s);
        }
    }
    core.sort_by_key(|s| s.slot_num);

    let mut desired_core: Vec<&SlotLine> = Vec::new();
    for &kind in desired {
        let Some(found) = core.iter().find(|s| s.kind == kind) else {
            return SlotRewrite::Blocked(
                "Khối ps-t không khớp bộ texture chuẩn — giữ nguyên thứ tự slot".into(),
            );
        };
        desired_core.push(*found);
    }
    if desired_core.len() != core.len() {
        return SlotRewrite::Blocked(
            "Khối ps-t có nhiều dòng cùng loại texture — giữ nguyên thứ tự slot".into(),
        );
    }

    let target_slots = desired.len() as u32;
    let mut already_ok = restore_indices.is_empty();
    if already_ok {
        for (k, s) in core.iter().enumerate() {
            if s.index != desired_core[k].index || s.slot_num != k as u32 {
                already_ok = false;
                break;
            }
        }
    }
    if already_ok && other.iter().any(|o| o.slot_num < target_slots) {
        already_ok = false;
    }

    if already_ok {
        return SlotRewrite::Ok {
            lines: orig_lines[sub.start..sub.end].to_vec(),
            reordered: false,
        };
    }

    if core.iter().any(|s| s.slot_num > 2) {
        return SlotRewrite::Blocked(
            "Thứ tự ps-t chưa chuẩn nhưng dùng slot từ ps-t3 trở lên — không tự sắp lại để tránh hỏng shader".into(),
        );
    }
    if let Some(o) = other.iter().find(|o| o.slot_num < target_slots) {
        return SlotRewrite::Blocked(format!(
            "Khối ps-t dùng chung slot ps-t{} với texture khác — không tự sắp lại",
            o.slot_num
        ));
    }
    let block_key = branch_keys
        .get(&sub.start)
        .map(String::as_str)
        .unwrap_or("");
    for (k, line) in orig_lines.iter().enumerate().take(sec.end).skip(sec.start) {
        if k >= sub.start && k < sub.end {
            continue;
        }
        if let Some(c) = rx().ps_t.captures(line) {
            let num = c["num"].parse::<u32>().unwrap_or(u32::MAX);
            if num < target_slots {
                let other_key = branch_keys.get(&k).map(String::as_str).unwrap_or("");
                if other_key == block_key {
                    return SlotRewrite::Blocked(format!(
                        "Khối ps-t dùng chung slot ps-t{num} với dòng khác trong cùng nhánh — không tự sắp lại"
                    ));
                }
            }
        }
    }

    let mut assigned: HashMap<usize, String> = HashMap::new();
    let mut core_positions: Vec<usize> = core.iter().map(|s| s.index).collect();
    core_positions.sort_unstable();
    for (slot_idx, &line_pos) in core_positions.iter().enumerate() {
        let s = desired_core[slot_idx];
        assigned.insert(
            line_pos,
            format!("{}ps-t{}{}{}", s.indent, slot_idx, s.sep, s.value),
        );
    }

    let mut out = Vec::with_capacity(sub.end - sub.start);
    let mut reordered = false;
    for line_pos in sub.start..sub.end {
        if let Some(new_line) = assigned.get(&line_pos) {
            if new_line != &orig_lines[line_pos] {
                reordered = true;
            }
            out.push(new_line.clone());
        } else {
            out.push(orig_lines[line_pos].clone());
        }
    }
    SlotRewrite::Ok {
        lines: out,
        reordered,
    }
}

fn detect_legacy_shader_fix(lines: &[String], sections: &[SectionSpan]) -> Option<(usize, String)> {
    const LEGACY_SECTIONS: [&str; 4] = [
        "ShaderRegexCharReflection",
        "ShaderRegexCharOutline",
        "CommandListReflectionTexture",
        "CommandListOutline",
    ];
    for sec in sections {
        let bare = sec.name.rsplit('\\').next().unwrap_or(&sec.name);
        if LEGACY_SECTIONS.iter().any(|l| bare.eq_ignore_ascii_case(l)) {
            return Some((
                sec.start + 1,
                format!(
                    "Còn khối shader fix cũ của AGMG [{}] — xung đột với ORFix, nên gỡ thủ công",
                    sec.name
                ),
            ));
        }
    }
    for (i, line) in lines.iter().enumerate() {
        if !is_comment(line) && line.to_ascii_lowercase().contains("$characterib") {
            return Some((
                i + 1,
                "Còn biến $CharacterIB (shader fix cũ của AGMG) — xung đột với ORFix, nên gỡ thủ công"
                    .into(),
            ));
        }
    }
    None
}

fn is_texfx_resource(val: &str, resources: &HashMap<String, String>) -> bool {
    let name = last_name_part(&clean_resource_val(val)).to_ascii_lowercase();
    if name.is_empty() || name == "null" {
        return false;
    }
    if name.contains("texfx") {
        return true;
    }
    resources
        .get(&name)
        .is_some_and(|f| f.to_ascii_lowercase().contains("texfx"))
}

fn apply_compat_rules(
    lines: Vec<String>,
    options: FixOptions,
    texfx_target: Option<&str>,
    issues: &mut Vec<PlannedIssue>,
    utf8_writable: bool,
) -> Vec<String> {
    let r = rx();
    let sections = parse_sections(&lines);
    if sections.is_empty() {
        return lines;
    }
    let resources = collect_resource_files(&lines, &sections);
    let mut output = Vec::with_capacity(lines.len() + 8);
    let mut cursor = 0;

    for sec in &sections {
        while cursor < sec.start && cursor < lines.len() {
            output.push(lines[cursor].clone());
            cursor += 1;
        }
        let is_tex_override = sec.key.contains("textureoverride");
        let mut has_this = false;
        let mut has_texfx_run = false;
        let mut face_idx: Option<usize> = None;
        let mut face_val = String::new();
        let mut ps69_idx: Option<usize> = None;
        let mut ps69_val = String::new();
        let mut orfix_run_idx: Option<usize> = None;

        for (i, line) in lines.iter().enumerate().take(sec.end).skip(sec.start + 1) {
            if is_comment(line) {
                continue;
            }
            if let Some(c) = r.ps_t0.captures(line) {
                let val = c["val"].trim().to_owned();
                if face_idx.is_none() && is_face_diffuse(&val) {
                    face_idx = Some(i);
                    face_val = val;
                }
            }
            if let Some(c) = r.ps_t69.captures(line) {
                ps69_idx = Some(i);
                ps69_val = c["val"].trim().to_owned();
            }
            if r.this_assign.is_match(line) {
                has_this = true;
            }
            if let Some(rv) = run_value(line) {
                if is_texfx_run(&rv) {
                    has_texfx_run = true;
                }
                if orfix_run_idx.is_none() && is_orfix_family(&rv) {
                    orfix_run_idx = Some(i);
                }
            }
        }

        let mut replace_face: Option<usize> = None;
        if is_tex_override && !has_this {
            if let Some(fidx) = face_idx {
                if options.face_fix {
                    replace_face = Some(fidx);
                    issues.push(PlannedIssue {
                        line: fidx + 1,
                        severity: "warning",
                        message: format!(
                            "[{}] Face Fix: chuyển {} từ ps-t0 sang this (sửa lỗi mất makeup / vòng trắng ở mặt)",
                            sec.name, face_val
                        ),
                        fixable: utf8_writable,
                    });
                } else {
                    issues.push(PlannedIssue {
                        line: fidx + 1,
                        severity: "warning",
                        message: format!(
                            "[{}] Nghi lỗi mặt: {} đang nằm ở ps-t0 — bật tùy chọn Face Fix nếu nhân vật mất makeup hoặc có vòng trắng ở mặt",
                            sec.name, face_val
                        ),
                        fixable: false,
                    });
                }
            }
        }

        let mut insert_texfx_at: Option<(usize, String)> = None;
        if is_tex_override && !has_texfx_run {
            if let Some(pidx) = ps69_idx {
                if is_texfx_resource(&ps69_val, &resources) {
                    if let Some(target) = texfx_target {
                        let at = orfix_run_idx.unwrap_or(pidx + 1);
                        let line_text = format!("{}run = {target}", indent_of(&lines[pidx]));
                        insert_texfx_at = Some((at, line_text));
                        issues.push(PlannedIssue {
                            line: pidx + 1,
                            severity: "warning",
                            message: format!(
                                "[{}] Thiếu run = {target} cho vật liệu trong suốt TexFx ({ps69_val})",
                                sec.name
                            ),
                            fixable: utf8_writable,
                        });
                    } else {
                        issues.push(PlannedIssue {
                            line: pidx + 1,
                            severity: "warning",
                            message: format!(
                                "[{}] Mod dùng TexFx ({ps69_val}) nhưng chưa thấy CommandList\\TexFx\\Transparency trong thư mục Mods — cài TexFx.ini rồi quét lại",
                                sec.name
                            ),
                            fixable: false,
                        });
                    }
                }
            }
        }

        for i in sec.start..sec.end {
            if let Some((at, ref text)) = insert_texfx_at {
                if i == at {
                    output.push(text.clone());
                }
            }
            if replace_face == Some(i) {
                output.push(format!("{}this = {face_val}", indent_of(&lines[i])));
                continue;
            }
            output.push(lines[i].clone());
        }
        if let Some((at, ref text)) = insert_texfx_at {
            if at == sec.end {
                output.push(text.clone());
            }
        }
        cursor = sec.end;
    }

    while cursor < lines.len() {
        output.push(lines[cursor].clone());
        cursor += 1;
    }

    // Legacy Ningguang Blend 119 diagnostic.
    if sections.iter().any(|s| s.key.contains("ningguang")) {
        for (i, line) in output.iter().enumerate() {
            if let Some(c) = r.filename.captures(line) {
                if c["val"].to_ascii_lowercase().contains("ningguangblend.buf") {
                    issues.push(PlannedIssue {
                        line: i + 1,
                        severity: "warning",
                        message: format!(
                            "Mod Ningguang cũ dùng {} (Blend 119) — cần sửa tay hoặc migrate theo bản game mới",
                            c["val"].trim()
                        ),
                        fixable: false,
                    });
                    break;
                }
            }
        }
    }

    output
}

/// SAFE-004 + structural validator: guarantees hashes, sections, and if/endif balance never drift.
fn validate_edit(before: &[String], after: &[String]) -> Result<()> {
    let r = rx();
    let hashes = |lines: &[String]| -> Vec<String> {
        lines
            .iter()
            .filter(|l| !is_comment(l))
            .filter_map(|l| {
                r.hash
                    .captures(l)
                    .map(|c| c["val"].trim().to_ascii_lowercase())
            })
            .collect()
    };
    if hashes(before) != hashes(after) {
        return Err("Vi phạm bảo vệ SAFE-004: khai báo hash bị thay đổi".into());
    }
    let secs = |lines: &[String]| -> Vec<String> {
        parse_sections(lines).into_iter().map(|s| s.key).collect()
    };
    if secs(before) != secs(after) {
        return Err("Cấu trúc section INI thay đổi ngoài dự kiến".into());
    }
    let flow_balance = |lines: &[String]| -> i32 {
        let mut depth = 0;
        for l in lines {
            if is_comment(l) {
                continue;
            }
            match classify_flow(l) {
                FlowKind::If => depth += 1,
                FlowKind::EndIf => depth -= 1,
                _ => {}
            }
        }
        depth
    };
    if flow_balance(before) != flow_balance(after) {
        return Err("Cân bằng nhánh if/endif bị thay đổi".into());
    }
    Ok(())
}

fn plan_ini(
    text: &str,
    base_dir: Option<&Path>,
    texfx_target: Option<&str>,
    options: FixOptions,
    utf8_writable: bool,
) -> IniPlan {
    let lines: Vec<String> = text.lines().map(str::to_owned).collect();
    let sections = parse_sections(&lines);
    let resources = collect_resource_files(&lines, &sections);
    let guard = CallGuard::new(&lines, &sections);
    let mut issues = Vec::new();

    if let Some((line, msg)) = detect_legacy_shader_fix(&lines, &sections) {
        issues.push(PlannedIssue {
            line,
            severity: "warning",
            message: msg,
            fixable: false,
        });
    }

    let mut out = Vec::with_capacity(lines.len() + 16);
    let mut cursor = 0usize;

    for sec in &sections {
        while cursor < sec.start {
            out.push(lines[cursor].clone());
            cursor += 1;
        }
        let eligible_header =
            sec.key.starts_with("textureoverride") || sec.key.starts_with("commandlist");
        if !eligible_header
            || is_excluded_section(&sec.name)
            || section_overrides_face_diffuse(&lines, sec)
        {
            while cursor < sec.end {
                out.push(lines[cursor].clone());
                cursor += 1;
            }
            continue;
        }

        let sub_blocks = collect_sub_blocks(&lines, sec);
        if sub_blocks.is_empty() {
            while cursor < sec.end {
                out.push(lines[cursor].clone());
                cursor += 1;
            }
            continue;
        }

        let branch_keys = compute_branch_keys(&lines, sec.start, sec.end);
        let has_branches = lines[sec.start + 1..sec.end]
            .iter()
            .any(|l| !is_comment(l) && classify_flow(l) != FlowKind::None);

        for sub in sub_blocks {
            if sub.start < cursor {
                continue;
            }
            while cursor < sub.start {
                out.push(lines[cursor].clone());
                cursor += 1;
            }

            let restore_indices = check_commented_restore(&sub, base_dir, &resources);
            let active_slots: Vec<SlotLine> = sub
                .slots
                .iter()
                .filter(|s| !s.commented || restore_indices.contains(&s.index))
                .cloned()
                .collect();

            let count_kind = |k: TexKind| active_slots.iter().filter(|s| s.kind == k).count();
            let has_normal = count_kind(TexKind::NormalMap) == 1;
            let has_diffuse = count_kind(TexKind::Diffuse) == 1;
            let has_light = count_kind(TexKind::LightMap) == 1;
            let has_metal = count_kind(TexKind::MetalMap) == 1;
            let has_shadow = count_kind(TexKind::ShadowRamp) == 1;
            let core_total = active_slots
                .iter()
                .filter(|s| s.kind != TexKind::Other)
                .count();

            let is_orfix = has_normal && has_diffuse && has_light && core_total == 3;
            let is_nnfix_2 = !has_normal && has_diffuse && has_light && core_total == 2;
            let is_nnfix_4 = !has_normal
                && has_diffuse
                && has_light
                && has_metal
                && has_shadow
                && core_total == 4
                && active_slots
                    .iter()
                    .filter(|s| s.kind != TexKind::Other)
                    .all(|s| s.slot_num <= 3);

            if !is_orfix && !is_nnfix_2 && !is_nnfix_4 {
                while cursor < sub.end {
                    out.push(lines[cursor].clone());
                    cursor += 1;
                }
                continue;
            }

            let required_run = if is_orfix { ORFIX_RUN } else { NNFIX_RUN };
            let required_label = if is_orfix { "ORFix" } else { "NNFix" };

            // Step 1: Slot reorder / commented slot restoration (only for 2-slot and 3-slot blocks).
            let (block_lines, reordered) = if is_nnfix_4 {
                (lines[sub.start..sub.end].to_vec(), false)
            } else {
                let desired: &[TexKind] = if is_orfix {
                    &[TexKind::NormalMap, TexKind::Diffuse, TexKind::LightMap]
                } else {
                    &[TexKind::Diffuse, TexKind::LightMap]
                };
                match build_slot_rewrite(
                    &lines,
                    &sub,
                    &active_slots,
                    &restore_indices,
                    desired,
                    sec,
                    &branch_keys,
                ) {
                    SlotRewrite::Ok {
                        lines: bl,
                        reordered,
                    } => (bl, reordered),
                    SlotRewrite::Blocked(note) => {
                        issues.push(PlannedIssue {
                            line: sub.start + 1,
                            severity: "warning",
                            message: format!("[{}] {note}", sec.name),
                            fixable: false,
                        });
                        while cursor < sub.end {
                            out.push(lines[cursor].clone());
                            cursor += 1;
                        }
                        continue;
                    }
                }
            };

            let branch_note = if has_branches {
                " (mod gộp/nhánh if)"
            } else {
                ""
            };
            let reorder_msg = if !restore_indices.is_empty() {
                Some("khôi phục dòng ps-t bị comment và chuẩn hóa thứ tự slot")
            } else if reordered {
                Some(if is_orfix {
                    "lệch thứ tự ps-t0/1/2 (gây ám xanh/vàng) — sắp lại NormalMap/Diffuse/LightMap"
                } else {
                    "lệch thứ tự ps-t0/1 (gây ám xanh/vàng) — sắp lại Diffuse/LightMap"
                })
            } else {
                None
            };

            // Step 2: Inspect runs after this sub-block.
            let run_scan = scan_for_run(&lines, sub.end, sec.end);
            let has_gimi = run_scan
                .run_group
                .iter()
                .any(|&idx| run_value(&lines[idx]).is_some_and(|v| is_gimi_run(&v)));
            let has_exact_run = run_scan.run_group.iter().any(|&idx| {
                run_value(&lines[idx]).is_some_and(|v| v.eq_ignore_ascii_case(required_run))
            });
            let wrong_family_idx = run_scan.run_group.iter().copied().find(|&idx| {
                run_value(&lines[idx])
                    .is_some_and(|v| is_orfix_family(&v) && !v.eq_ignore_ascii_case(required_run))
            });

            if has_gimi || has_exact_run {
                if let Some(rmsg) = reorder_msg {
                    issues.push(PlannedIssue {
                        line: sub.start + 1,
                        severity: "warning",
                        message: format!("[{}] {rmsg}{branch_note}", sec.name),
                        fixable: utf8_writable,
                    });
                }
                out.extend(block_lines);
                cursor = sub.end;
                continue;
            }

            if let Some(widx) = wrong_family_idx {
                let old_val = run_value(&lines[widx]).unwrap_or_default();
                if run_scan.shared_after_endif {
                    if let Some(rmsg) = reorder_msg {
                        issues.push(PlannedIssue {
                            line: sub.start + 1,
                            severity: "warning",
                            message: format!("[{}] {rmsg}{branch_note}", sec.name),
                            fixable: utf8_writable,
                        });
                    }
                    issues.push(PlannedIssue {
                        line: sub.start + 1,
                        severity: "warning",
                        message: format!(
                            "[{}] Nhánh dùng {required_label} nhưng lệnh dùng chung sau endif là {old_val} — cần tách lệnh run vào từng nhánh",
                            sec.name
                        ),
                        fixable: false,
                    });
                    out.extend(block_lines);
                    cursor = sub.end;
                    continue;
                }
                let mut parts = Vec::new();
                if let Some(rmsg) = reorder_msg {
                    parts.push(rmsg.to_owned());
                }
                parts.push(format!(
                    "gọi sai loại ({old_val}) — đổi sang {required_label}"
                ));
                issues.push(PlannedIssue {
                    line: sub.start + 1,
                    severity: "warning",
                    message: format!("[{}] {}{branch_note}", sec.name, parts.join("; ")),
                    fixable: utf8_writable,
                });
                out.extend(block_lines);
                for idx in sub.end..widx {
                    out.push(lines[idx].clone());
                }
                out.push(format!("{}run = {required_run}", indent_of(&lines[widx])));
                cursor = widx + 1;
                continue;
            }

            // Missing ORFix/NNFix run: check SAFE-002 cross-section guard first.
            match guard.check(&lines, sec, required_run) {
                GuardVerdict::AlreadyCovered => {
                    if let Some(rmsg) = reorder_msg {
                        issues.push(PlannedIssue {
                            line: sub.start + 1,
                            severity: "warning",
                            message: format!("[{}] {rmsg}{branch_note}", sec.name),
                            fixable: utf8_writable,
                        });
                    }
                    out.extend(block_lines);
                    cursor = sub.end;
                    continue;
                }
                GuardVerdict::Ambiguous(reason) => {
                    if let Some(rmsg) = reorder_msg {
                        issues.push(PlannedIssue {
                            line: sub.start + 1,
                            severity: "warning",
                            message: format!("[{}] {rmsg}{branch_note}", sec.name),
                            fixable: utf8_writable,
                        });
                    }
                    issues.push(PlannedIssue {
                        line: sub.start + 1,
                        severity: "warning",
                        message: reason,
                        fixable: false,
                    });
                    out.extend(block_lines);
                    cursor = sub.end;
                    continue;
                }
                GuardVerdict::Allow => {}
            }

            let mut parts = Vec::new();
            if let Some(rmsg) = reorder_msg {
                parts.push(rmsg.to_owned());
            }
            parts.push(format!("Thiếu {required_label}"));
            issues.push(PlannedIssue {
                line: sub.start + 1,
                severity: "warning",
                message: format!("[{}] {}{branch_note}", sec.name, parts.join("; ")),
                fixable: utf8_writable,
            });

            let run_indent = active_slots
                .first()
                .map(|s| s.indent.as_str())
                .unwrap_or("");
            out.extend(block_lines);
            // If next non-blank line is TexFx Transparency (TEX-001), insert ORFix/NNFix BEFORE it
            // (right after the ps-t block + ps-t69).
            out.push(format!("{run_indent}run = {required_run}"));
            cursor = sub.end;
        }

        while cursor < sec.end {
            out.push(lines[cursor].clone());
            cursor += 1;
        }
    }

    while cursor < lines.len() {
        out.push(lines[cursor].clone());
        cursor += 1;
    }

    let final_lines = apply_compat_rules(out, options, texfx_target, &mut issues, utf8_writable);
    let changed = final_lines != lines;
    IniPlan {
        new_lines: final_lines,
        issues,
        changed,
    }
}

fn find_texfx_in_dir(dir: &Path) -> Option<String> {
    if !dir.is_dir() {
        return None;
    }
    let mut found: BTreeSet<String> = BTreeSet::new();
    let r = rx();
    for entry in WalkDir::new(dir)
        .follow_links(false)
        .max_depth(4)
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
        let Ok(bytes) = fs::read(entry.path()) else {
            continue;
        };
        let text = decode_lossy(&bytes);
        for line in text.lines() {
            if let Some(c) = r.section.captures(line) {
                let name = c["name"].trim();
                if name.to_ascii_lowercase().contains("commandlist")
                    && r.texfx_section.is_match(name)
                {
                    found.insert(name.to_owned());
                }
            }
        }
    }
    for suffix in [".1", ".0", ""] {
        let want = format!("transparency{suffix}");
        if let Some(hit) = found
            .iter()
            .find(|n| n.to_ascii_lowercase().ends_with(&want))
        {
            return Some(hit.clone());
        }
    }
    found.into_iter().next()
}

pub fn read_orfix_version(bytes: &[u8]) -> Option<String> {
    let text = decode_lossy(bytes);
    for line in text.lines().take(60) {
        let trimmed = line.trim();
        if !trimmed.starts_with(';') {
            continue;
        }
        let body = trimmed.trim_start_matches(';').trim();
        let prefix = "ORFix.ini Version";
        if body.len() >= prefix.len() && body[..prefix.len()].eq_ignore_ascii_case(prefix) {
            let ver = body[prefix.len()..].trim();
            if !ver.is_empty() {
                return Some(ver.to_owned());
            }
        }
    }
    None
}

pub fn find_duplicate_orfix(mods_path: &Path) -> Vec<String> {
    let mut duplicates = Vec::new();
    if !mods_path.is_dir() {
        return duplicates;
    }
    for entry in WalkDir::new(mods_path)
        .follow_links(false)
        .into_iter()
        .filter_entry(|e| e.depth() == 0 || !is_disabled_name(&e.file_name().to_string_lossy()))
        .filter_map(|e| e.ok())
        .filter(|e| e.file_type().is_file())
    {
        let p = entry.path();
        if p.parent() == Some(mods_path) {
            continue;
        }
        let name = p
            .file_name()
            .and_then(|n| n.to_str())
            .unwrap_or("")
            .to_ascii_lowercase();
        if name == "orfix.ini" || name == "orfixapi.ini" {
            let rel = p
                .strip_prefix(mods_path)
                .unwrap_or(p)
                .to_string_lossy()
                .into_owned();
            duplicates.push(rel);
        }
    }
    duplicates.sort();
    duplicates
}

pub fn validate_orfix_bytes(bytes: &[u8]) -> Result<()> {
    if bytes.len() < 1024 {
        return Err("ORFix.ini tải về quá nhỏ".into());
    }
    let text = decode_lossy(bytes).to_ascii_lowercase();
    if !text.contains(r"namespace = global\orfix") {
        return Err(r"ORFix.ini thiếu dòng namespace = global\ORFix".into());
    }
    if !text.contains("[commandlistorfix]") {
        return Err("ORFix.ini thiếu section [CommandListORFix]".into());
    }
    if !text.contains("[commandlistnnfix]") {
        return Err("ORFix.ini thiếu section [CommandListNNFix]".into());
    }
    Ok(())
}

pub fn validate_orfix_api_bytes(bytes: &[u8]) -> Result<()> {
    if bytes.len() < 64 {
        return Err("ORFixAPI.ini tải về quá nhỏ".into());
    }
    let text = decode_lossy(bytes).to_ascii_lowercase();
    if !text.contains("[commandlistsettextures]") {
        return Err("ORFixAPI.ini thiếu section [CommandListSetTextures]".into());
    }
    Ok(())
}

pub fn orfix_status(store: &Store) -> OrFixStatus {
    let mods_path = Path::new(&store.db.settings.mods_path);
    if store.db.settings.mods_path.trim().is_empty() || !mods_path.is_dir() {
        return OrFixStatus {
            mods_path_ready: false,
            orfix_exists: false,
            orfix_api_exists: false,
            version: None,
            duplicates: Vec::new(),
            texfx_target: None,
        };
    }
    let orfix_path = mods_path.join("ORFix.ini");
    let api_path = mods_path.join("ORFixAPI.ini");
    let orfix_bytes = fs::read(&orfix_path).ok();
    let version = orfix_bytes.as_deref().and_then(read_orfix_version);
    OrFixStatus {
        mods_path_ready: true,
        orfix_exists: orfix_bytes.is_some(),
        orfix_api_exists: api_path.is_file(),
        version,
        duplicates: find_duplicate_orfix(mods_path),
        texfx_target: find_texfx_in_dir(mods_path),
    }
}

pub async fn update_orfix(mods_path: &Path) -> Result<(bool, String)> {
    if !mods_path.is_dir() {
        return Err("Chưa cấu hình thư mục 3DMigoto/Mods hợp lệ trong Cài đặt".into());
    }
    let client = reqwest::Client::builder()
        .timeout(Duration::from_secs(20))
        .user_agent("HoYoLauncherMods/3.0")
        .build()
        .map_err(store::err)?;

    let orfix_bytes = client
        .get(ORFIX_URL)
        .send()
        .await
        .map_err(|e| format!("Không tải được ORFix.ini: {e}"))?
        .error_for_status()
        .map_err(store::err)?
        .bytes()
        .await
        .map_err(store::err)?;
    validate_orfix_bytes(&orfix_bytes)?;

    let api_bytes = client
        .get(ORFIX_API_URL)
        .send()
        .await
        .map_err(|e| format!("Không tải được ORFixAPI.ini: {e}"))?
        .error_for_status()
        .map_err(store::err)?
        .bytes()
        .await
        .map_err(store::err)?;
    validate_orfix_api_bytes(&api_bytes)?;

    let orfix_path = mods_path.join("ORFix.ini");
    let api_path = mods_path.join("ORFixAPI.ini");
    let old_orfix = fs::read(&orfix_path).ok();
    let old_api = fs::read(&api_path).ok();
    let orfix_changed = old_orfix.as_deref() != Some(orfix_bytes.as_ref());
    let api_changed = old_api.as_deref() != Some(api_bytes.as_ref());

    if orfix_changed {
        store::atomic_write(&orfix_path, &orfix_bytes)?;
    }
    if api_changed {
        store::atomic_write(&api_path, &api_bytes)?;
    }

    let ver = read_orfix_version(&orfix_bytes)
        .map(|v| format!(" (v{v})"))
        .unwrap_or_default();
    let updated = orfix_changed || api_changed;
    let mut msg = if updated {
        format!("Đã cập nhật ORFix.ini / ORFixAPI.ini vào thư mục Mods{ver}")
    } else {
        format!("ORFix.ini / ORFixAPI.ini đã là bản mới nhất{ver}")
    };
    let dups = find_duplicate_orfix(mods_path);
    if !dups.is_empty() {
        msg.push_str(&format!(
            ". Cảnh báo: còn {} bản ORFix trùng trong thư mục con ({})",
            dups.len(),
            dups.iter().take(2).cloned().collect::<Vec<_>>().join(", ")
        ));
    }
    Ok((updated, msg))
}

#[cfg(test)]
pub fn scan(store: &Store, category: Option<&str>) -> Vec<Issue> {
    scan_with_options(store, category, FixOptions::default())
}

pub fn scan_with_options(store: &Store, category: Option<&str>, options: FixOptions) -> Vec<Issue> {
    let file_re = &rx().filename;
    let texfx_target = if !store.db.settings.mods_path.trim().is_empty() {
        find_texfx_in_dir(Path::new(&store.db.settings.mods_path))
    } else {
        None
    };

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
                entry.depth() == 0 || !is_disabled_name(&entry.file_name().to_string_lossy())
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
            if extension != "ini" || is_library_ini(p) {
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
                if is_comment(line) {
                    continue;
                }
                if let Some(c) = file_re.captures(line) {
                    let value = c["val"].trim().trim_matches('"');
                    if !value.is_empty()
                        && !value.contains('$')
                        && !value.contains('*')
                        && !value.starts_with("Resource")
                    {
                        let file = p.parent().unwrap_or(Path::new("")).join(value);
                        if !file.exists() {
                            add(
                                i + 1,
                                "error",
                                format!(
                                    "Thiếu tài nguyên: {value}. Cần khôi phục file gốc hoặc sửa đường dẫn INI."
                                ),
                                false,
                            );
                        }
                    }
                }
            }
            let plan = plan_ini(
                &text,
                p.parent(),
                texfx_target.as_deref(),
                options,
                decoded.is_some(),
            );
            for pi in plan.issues {
                add(pi.line, pi.severity, pi.message, pi.fixable);
            }
        }
    }
    result
}

#[cfg(test)]
pub fn apply(store: &mut Store, selected: Vec<String>) -> Result<usize> {
    apply_with_options(store, selected, FixOptions::default())
}

pub fn apply_with_options(
    store: &mut Store,
    selected: Vec<String>,
    options: FixOptions,
) -> Result<usize> {
    let issues = scan_with_options(store, None, options);
    let texfx_target = if !store.db.settings.mods_path.trim().is_empty() {
        find_texfx_in_dir(Path::new(&store.db.settings.mods_path))
    } else {
        None
    };

    let mut files = BTreeSet::new();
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
        let orig_lines: Vec<String> = text.lines().map(str::to_owned).collect();
        let plan = plan_ini(&text, path.parent(), texfx_target.as_deref(), options, true);
        if !plan.changed {
            continue;
        }
        validate_edit(&orig_lines, &plan.new_lines)?;

        let newline = if text.contains("\r\n") { "\r\n" } else { "\n" };
        let mut result = plan.new_lines.join(newline);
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
        backups.push(json!({
            "file": path,
            "backup": backup,
            "after": base64::Engine::encode(&base64::engine::general_purpose::STANDARD, &data)
        }));
    }

    let count = backups.len();
    if count > 0 {
        for (_, backup, original, _) in &changes {
            store::atomic_write(backup, original)?;
        }
        let mut applied = 0;
        let old_history = store.db.fix_history.clone();
        let scope_label = if options.face_fix {
            "Rust - ORFix / NNFix + Face Fix"
        } else {
            "Rust - ORFix / NNFix"
        };
        let result = (|| -> Result<()> {
            for (path, _, original, after) in &changes {
                if fs::read(path).map_err(store::err)? != *original {
                    return Err(format!("Tệp {} đã thay đổi trong khi quét", path.display()));
                }
                store::atomic_write(path, after)?;
                applied += 1;
            }
            store.db.fix_history.insert(
                0,
                json!({
                    "id": history_id,
                    "timestampUtc": store::now(),
                    "scopeLabel": scope_label,
                    "issueCount": count,
                    "resultMessage": format!("Đã sửa {count} file"),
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
