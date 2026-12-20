//! Foreground dialogue detection ported from AutoSkipStoryV2Plugin.
use crate::{game, store::Result};
use std::{
    ffi::c_void,
    ptr,
    sync::atomic::{AtomicBool, AtomicU32, Ordering},
    time::Duration,
};
use windows_sys::Win32::{
    Foundation::{HWND, POINT, RECT},
    UI::{
        Input::KeyboardAndMouse::GetAsyncKeyState,
        WindowsAndMessaging::{
            GetClientRect, GetForegroundWindow, GetWindowThreadProcessId, IsIconic, PostMessageW,
            WM_ACTIVATE, WM_LBUTTONDOWN, WM_LBUTTONUP,
        },
    },
};

type Handle = *mut c_void;
#[repr(C)]
struct BitmapHeader {
    size: u32,
    width: i32,
    height: i32,
    planes: u16,
    bits: u16,
    compression: u32,
    image_size: u32,
    x_ppm: i32,
    y_ppm: i32,
    used: u32,
    important: u32,
}
#[repr(C)]
struct BitmapInfo {
    header: BitmapHeader,
    colors: u32,
}
#[link(name = "user32")]
extern "system" {
    fn GetDC(hwnd: HWND) -> Handle;
    fn ReleaseDC(hwnd: HWND, dc: Handle) -> i32;
    fn ClientToScreen(hwnd: HWND, point: *mut POINT) -> i32;
}
#[link(name = "gdi32")]
extern "system" {
    fn CreateCompatibleDC(dc: Handle) -> Handle;
    fn DeleteDC(dc: Handle) -> i32;
    fn CreateDIBSection(
        dc: Handle,
        info: *const BitmapInfo,
        usage: u32,
        bits: *mut Handle,
        section: Handle,
        offset: u32,
    ) -> Handle;
    fn SelectObject(dc: Handle, object: Handle) -> Handle;
    fn DeleteObject(object: Handle) -> i32;
    fn StretchBlt(
        dest: Handle,
        x: i32,
        y: i32,
        w: i32,
        h: i32,
        src: Handle,
        sx: i32,
        sy: i32,
        sw: i32,
        sh: i32,
        rop: u32,
    ) -> i32;
}

#[derive(Clone, Copy)]
struct Region {
    x: i32,
    y: i32,
    w: i32,
    h: i32,
}
fn capture(origin: POINT, region: Region, w: usize, h: usize) -> Option<Vec<u8>> {
    if region.w <= 0 || region.h <= 0 {
        return None;
    }
    unsafe {
        let screen = GetDC(ptr::null_mut());
        if screen.is_null() {
            return None;
        }
        let mem = CreateCompatibleDC(screen);
        if mem.is_null() {
            ReleaseDC(ptr::null_mut(), screen);
            return None;
        }
        let info = BitmapInfo {
            header: BitmapHeader {
                size: 40,
                width: w as i32,
                height: -(h as i32),
                planes: 1,
                bits: 32,
                compression: 0,
                image_size: 0,
                x_ppm: 0,
                y_ppm: 0,
                used: 0,
                important: 0,
            },
            colors: 0,
        };
        let mut bits = ptr::null_mut();
        let dib = CreateDIBSection(mem, &info, 0, &mut bits, ptr::null_mut(), 0);
        let mut data = None;
        if !dib.is_null() && !bits.is_null() {
            let previous = SelectObject(mem, dib);
            if StretchBlt(
                mem,
                0,
                0,
                w as i32,
                h as i32,
                screen,
                origin.x + region.x,
                origin.y + region.y,
                region.w,
                region.h,
                0x00cc0020,
            ) != 0
            {
                data = Some(std::slice::from_raw_parts(bits as *const u8, w * h * 4).to_vec());
            }
            SelectObject(mem, previous);
            DeleteObject(dib);
        }
        DeleteDC(mem);
        ReleaseDC(ptr::null_mut(), screen);
        data
    }
}

const TEMPLATES: &[u8] = include_bytes!("../assets/story-icons.bin");
const WINDOWS: [(usize, usize, usize, usize); 5] = [
    (44, 22, 58, 34),
    (44, 22, 58, 34),
    (232, 22, 270, 34),
    (306, 22, 344, 34),
    (380, 22, 418, 34),
];
fn luminance(p: &[u8]) -> u8 {
    ((p[0] as u32 * 29 + p[1] as u32 * 150 + p[2] as u32 * 77) >> 8) as u8
}
struct Matcher {
    mask: Vec<(usize, usize)>,
    weights: Vec<Vec<f64>>,
    norms: Vec<f64>,
}
impl Matcher {
    fn new() -> Self {
        let mask: Vec<_> = (2..39)
            .flat_map(|y| (2..39).map(move |x| (x, y)))
            .filter(|&(x, y)| {
                let dx = x as i32 - 20;
                let dy = y as i32 - 20;
                dx * dx + dy * dy <= 306
            })
            .collect();
        let mut weights = vec![];
        let mut norms = vec![];
        for template in TEMPLATES.chunks_exact(41 * 41) {
            let mean = mask
                .iter()
                .map(|&(x, y)| template[y * 41 + x] as f64)
                .sum::<f64>()
                / mask.len() as f64;
            let centered: Vec<_> = mask
                .iter()
                .map(|&(x, y)| template[y * 41 + x] as f64 - mean)
                .collect();
            norms.push(centered.iter().map(|v| v * v).sum::<f64>().sqrt());
            weights.push(centered);
        }
        Self {
            mask,
            weights,
            norms,
        }
    }
    fn detect(&self, top: &[u8], hp: &[u8], threshold: f64) -> bool {
        let gray: Vec<_> = top.chunks_exact(4).map(luminance).collect();
        let Some(min) = gray.iter().min() else {
            return false;
        };
        let Some(max) = gray.iter().max() else {
            return false;
        };
        if max - min < 18 {
            return false;
        }
        let mut count = 0;
        let mut longest = 0;
        let mut thick = 0;
        for row in hp.chunks_exact(720 * 4) {
            let mut n = 0;
            let mut run = 0;
            for p in row.chunks_exact(4) {
                let g = p[1] as i32;
                if g > 140 && g - p[0] as i32 > 55 && g - p[2] as i32 > 55 {
                    n += 1;
                    run += 1;
                    longest = longest.max(run);
                } else {
                    run = 0;
                }
            }
            count = count.max(n);
            if n >= 60 {
                thick += 1;
            }
        }
        if count >= 90 && longest >= 30 && thick >= 3 {
            return false;
        }
        let mut scores = [-1.0f64; 5];
        for (i, &(x0, y0, x1, y1)) in WINDOWS.iter().enumerate() {
            for y in y0..=y1 {
                for x in x0..=x1 {
                    let mut sum = 0.0;
                    let mut sq = 0.0;
                    let mut cross = 0.0;
                    for (k, &(dx, dy)) in self.mask.iter().enumerate() {
                        let v = gray[(y + dy) * 520 + x + dx] as f64;
                        sum += v;
                        sq += v * v;
                        cross += v * self.weights[i][k];
                    }
                    let variance = sq - sum * sum / self.mask.len() as f64;
                    if variance > 1e-6 {
                        scores[i] = scores[i].max(cross / (variance.sqrt() * self.norms[i]));
                    }
                }
            }
        }
        let wraps = scores[2..]
            .iter()
            .filter(|&&score| score >= threshold)
            .count();
        (scores[0].max(scores[1]) >= threshold && wraps >= 1) || wraps >= 2
    }
}

#[derive(Clone, Copy)]
struct Component {
    x0: usize,
    y0: usize,
    x1: usize,
    y1: usize,
    count: usize,
    sx: usize,
    sy: usize,
}
impl Component {
    fn w(&self) -> usize {
        self.x1 - self.x0 + 1
    }
    fn h(&self) -> usize {
        self.y1 - self.y0 + 1
    }
}
fn components(mask: &[bool], w: usize, h: usize) -> Vec<Component> {
    let mut seen = vec![false; mask.len()];
    let mut result = vec![];
    for start in 0..mask.len() {
        if seen[start] || !mask[start] {
            continue;
        }
        let mut points = vec![start];
        seen[start] = true;
        let mut c = Component {
            x0: start % w,
            y0: start / w,
            x1: start % w,
            y1: start / w,
            count: 0,
            sx: 0,
            sy: 0,
        };
        while let Some(i) = points.pop() {
            let x = i % w;
            let y = i / w;
            c.x0 = c.x0.min(x);
            c.x1 = c.x1.max(x);
            c.y0 = c.y0.min(y);
            c.y1 = c.y1.max(y);
            c.count += 1;
            c.sx += x;
            c.sy += y;
            let adjacent = [
                (x.checked_sub(1), Some(y)),
                (Some(x + 1).filter(|&x| x < w), Some(y)),
                (Some(x), y.checked_sub(1)),
                (Some(x), Some(y + 1).filter(|&y| y < h)),
            ];
            for (x, y) in adjacent {
                if let (Some(x), Some(y)) = (x, y) {
                    let j = y * w + x;
                    if mask[j] && !seen[j] {
                        seen[j] = true;
                        points.push(j);
                    }
                }
            }
        }
        result.push(c);
    }
    result
}
fn option(data: &[u8], first: bool) -> Option<(usize, usize)> {
    let w = 240;
    let h = 240;
    let light: Vec<_> = data.chunks_exact(4).map(|p| luminance(p) > 165).collect();
    let mut bands = vec![];
    let mut start = None;
    let mut last = 0;
    for y in 0..h {
        let count = light[y * w..(y + 1) * w].iter().filter(|&&v| v).count();
        if count >= 7 {
            if start.is_none() {
                start = Some(y);
            }
            last = y;
        } else if let Some(s) = start {
            if y - last > 2 {
                bands.push((s, last));
                start = None;
            }
        }
    }
    if let Some(s) = start {
        bands.push((s, last));
    }
    if !first {
        bands.reverse();
    }
    for (y0, y1) in bands {
        let bh = y1 - y0 + 1;
        if !(21..=96).contains(&bh) {
            continue;
        }
        let mask = &light[y0 * w..(y1 + 1) * w];
        let count = mask.iter().filter(|&&v| v).count();
        if count < 480 || count as f64 / (w * bh) as f64 > 0.42 {
            continue;
        }
        let boxes = components(mask, w, bh);
        for bubble in &boxes {
            if !(11..=15).contains(&bubble.w())
                || !(20..=27).contains(&bubble.h())
                || !(57..=72).contains(&bubble.x0)
            {
                continue;
            }
            let fill = bubble.count as f64 / (bubble.w() * bubble.h()) as f64;
            if !(0.55..=0.82).contains(&fill) {
                continue;
            }
            let glyphs: Vec<_> = boxes
                .iter()
                .filter(|c| {
                    c.x0 > bubble.x1 && (3..=22).contains(&c.w()) && (6..=27).contains(&c.h())
                })
                .collect();
            if glyphs.len() >= 4 && glyphs.iter().map(|c| c.x1).max().unwrap_or(0) > bubble.x1 + 28
            {
                return Some((bubble.x1 + 28, y0 + (bubble.y0 + bubble.y1) / 2));
            }
        }
    }
    None
}
fn skip_dot(data: &[u8]) -> bool {
    let mask: Vec<_> = data
        .chunks_exact(4)
        .map(|p| {
            let (b, g, r) = (p[0] as i32, p[1] as i32, p[2] as i32);
            r > 150 && g > 105 && b < 180 && r - b > 45 && g - b > 10
        })
        .collect();
    components(&mask, 200, 80).iter().any(|c| {
        let x = c.sx as f64 / c.count as f64 / 200.0;
        let y = c.sy as f64 / c.count as f64 / 80.0;
        c.count >= 10 && (0.35..=0.65).contains(&x) && (0.25..=0.95).contains(&y)
    })
}

pub async fn run(
    game_path: String,
    interval: u64,
    threshold: f64,
    first: bool,
    cancel: &AtomicBool,
    clicks: &AtomicU32,
) -> Result<()> {
    let matcher = Matcher::new();
    while !cancel.load(Ordering::SeqCst) {
        if unsafe { GetAsyncKeyState(0x13) } < 0 {
            break;
        }
        // Capture only the configured game while it is in the foreground.
        {
            let pids = game::running(&game_path);
            let hwnd = unsafe { GetForegroundWindow() };
            let mut pid = 0;
            unsafe {
                GetWindowThreadProcessId(hwnd, &mut pid);
            }
            if !hwnd.is_null() && pids.contains(&pid) {
                let point = unsafe { std::mem::zeroed::<POINT>() };
                let mut origin = point;
                let mut rect = unsafe { std::mem::zeroed::<RECT>() };
                let valid = unsafe {
                    IsIconic(hwnd) == 0
                        && GetClientRect(hwnd, &mut rect) != 0
                        && ClientToScreen(hwnd, &mut origin) != 0
                };
                let cw = rect.right;
                let ch = rect.bottom;
                let s = ch as f64 / 1080.0;
                if valid && cw >= 640 && ch >= 360 {
                    let scale = |n: f64| (n * s).ceil() as i32;
                    let top = Region {
                        x: 0,
                        y: 0,
                        w: scale(520.0).min(cw),
                        h: scale(110.0).min(ch),
                    };
                    let hp = Region {
                        x: (cw / 2 - scale(384.0)).max(0),
                        y: ch - scale(108.0),
                        w: scale(720.0).min(cw),
                        h: scale(108.0),
                    };
                    if let (Some(top), Some(hp)) = (
                        capture(origin, top, 520, 110),
                        capture(origin, hp, 720, 120),
                    ) {
                        if matcher.detect(&top, &hp, threshold.clamp(0.82, 0.95)) {
                            let opt = Region {
                                x: (cw as f64 * 0.58) as i32,
                                y: (ch as f64 * 0.52) as i32,
                                w: (cw as f64 * 0.32).ceil() as i32,
                                h: (ch as f64 * 0.30).ceil() as i32,
                            };
                            let skip = Region {
                                x: (cw as f64 * 0.41) as i32,
                                y: (ch as f64 * 0.91) as i32,
                                w: (cw as f64 * 0.18).ceil() as i32,
                                h: (ch as f64 * 0.09).ceil() as i32,
                            };
                            let mut target = capture(origin, opt, 240, 240)
                                .and_then(|pixels| option(&pixels, first))
                                .map(|(x, y)| {
                                    (
                                        opt.x + x as i32 * opt.w / 240,
                                        opt.y + y as i32 * opt.h / 240,
                                    )
                                });
                            if target.is_none()
                                && capture(origin, skip, 200, 80)
                                    .is_some_and(|pixels| skip_dot(&pixels))
                            {
                                target = Some((skip.x + skip.w / 2, skip.y + skip.h / 2));
                            }
                            if let Some((x, y)) = target {
                                if unsafe { GetForegroundWindow() } == hwnd
                                    && !cancel.load(Ordering::SeqCst)
                                {
                                    let lparam = ((y as isize) << 16) | (x as isize & 0xffff);
                                    unsafe {
                                        PostMessageW(hwnd, WM_ACTIVATE, 1, 0);
                                        PostMessageW(hwnd, WM_LBUTTONDOWN, 1, lparam);
                                        PostMessageW(hwnd, WM_LBUTTONUP, 0, lparam);
                                    }
                                    clicks.fetch_add(1, Ordering::Relaxed);
                                }
                            }
                        }
                    }
                }
            }
        }
        // Do not hold a HWND across an async suspension.
        tokio::time::sleep(Duration::from_millis(interval.clamp(100, 2000))).await;
    }
    Ok(())
}
