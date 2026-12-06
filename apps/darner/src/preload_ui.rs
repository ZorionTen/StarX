//! The window shown while shaders are preloaded (F1's PRELOAD SHADERS, and the preload a
//! start runs by itself): what step it is at, how far, about how long it still takes, and
//! two buttons: play now (the preload stops, what it made is kept, and the next preload
//! goes on from there) or quit.
//!
//! The work is `darner preload <folder> --all` in a process of its own, as before; this
//! reads the lines it prints (they still go to the console window too) and shows them as a
//! ring of the three steps on the left and a bar under the text. `--all`: every pipeline
//! the title created in earlier runs is made (some 84,000, of which a run draws with about
//! 2,000), not only the ones those runs drew with, so a place seen for the first time has
//! its pipelines made already.
//!
//! The window says what the preload is doing as well as how far: the time in the step, a
//! line naming the activity from the last line read (opening the saved library, making
//! pipelines, saving it), and a note when the count has stood still for a minute while the
//! compiles go on. The preload's lines, and what it logs, are also written to
//! `<home>\logs\darner-preload-<time>.log`, which a player can attach to a report.
//!
//! Drawn by hand with GDI in the launcher's ZeeX palette (blue, violet and magenta, no
//! green), so it needs no manifest and no common controls.

use std::io::{BufRead, BufReader, Write};
use std::path::Path;
use std::process::{ChildStdin, Command, ExitStatus, Stdio};
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU8, AtomicUsize, Ordering};
use std::time::{Duration, Instant};

use crate::preload_gate::{self, Control};

/// How the preload ended.
pub(crate) enum Outcome {
    /// It ran to its end (or could not be started).
    Finished(std::io::Result<ExitStatus>),
    /// "Play now": stopped by the player; what was made is kept.
    PlayNow,
    /// The window was closed or "Quit" pressed: nothing is started.
    Quit,
}

use darner_core::i18n::{format as tr_format, text as tr};

/// The steps of a preload, as the window names them.
const STEPS: [&str; 3] = [
    "preload.step.translate",
    "preload.step.build",
    "preload.step.store",
];

/// What the preload is doing, from the last line that said.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Activity {
    None,
    /// Opening the saved pipeline library, before the first pipeline is made.
    Opening,
    /// Making pipelines; a slow one takes seconds.
    Building,
    /// Writing the library, the last thing step 3 does.
    Saving,
    /// A save found another Darner writing the library and was skipped.
    LockHeld,
}

/// A count standing still this long, with compiles going on, gets a note.
const STILL_AFTER: Duration = Duration::from_secs(60);

#[derive(Clone)]
struct Progress {
    /// 0 before the first line, then 1 to 3 ([`STEPS`]).
    step: usize,
    done: u64,
    total: u64,
    /// When the step's first count came, for the time left.
    since: Option<Instant>,
    /// When the step began, for the time in it.
    step_since: Option<Instant>,
    /// When the count last changed.
    changed: Option<Instant>,
    activity: Activity,
    /// A `compile memory` line was seen: the compiles are going on.
    compiling: bool,
}

impl Progress {
    const NEW: Progress = Progress {
        step: 0,
        done: 0,
        total: 0,
        since: None,
        step_since: None,
        changed: None,
        activity: Activity::None,
        compiling: false,
    };
}

static PROGRESS: Mutex<Progress> = Mutex::new(Progress::NEW);
/// The log file of this preload, for the window.
static LOG_PATH: Mutex<String> = Mutex::new(String::new());
/// The line that says the pipeline library was saved was seen (the preload's last step is done).
static SAVED: AtomicBool = AtomicBool::new(false);
/// `DARNER_PRELOAD_RESUME`: what the last preload left (the window says so), empty when nothing.
static RESUME: Mutex<String> = Mutex::new(String::new());
/// The preload's process ended by itself.
static ENDED: AtomicBool = AtomicBool::new(false);
/// 0: nothing chosen; 1: play now; 2: quit.
static CHOICE: AtomicU8 = AtomicU8::new(0);
/// The button under the pointer: 0 none, 1 play now, 2 quit.
static HOVER: AtomicU8 = AtomicU8::new(0);
/// The preload's controls (`DARNER_PRELOAD_CONTROLS=1`): the pipe to its stdin, the load
/// asked for in percent, and whether it is paused. Only the window changes them.
static CONTROL: Mutex<Option<ChildStdin>> = Mutex::new(None);
static LOAD: AtomicUsize = AtomicUsize::new(100);
static PAUSED: AtomicBool = AtomicBool::new(false);

/// Tells the preload (one line on its stdin). A preload that is gone is not an error here.
fn send(control: Control) {
    if let Some(pipe) = CONTROL.lock().unwrap_or_else(|e| e.into_inner()).as_mut() {
        let _ = writeln!(pipe, "{}", control.line()).and_then(|()| pipe.flush());
    }
}

/// A preset button or the pause button was pressed.
fn control(what: Control) {
    match what {
        Control::Limit(p) => LOAD.store(p, Ordering::Relaxed),
        Control::Pause => PAUSED.store(true, Ordering::Relaxed),
        Control::Go => PAUSED.store(false, Ordering::Relaxed),
    }
    send(what);
}

fn progress() -> Progress {
    PROGRESS.lock().unwrap_or_else(|e| e.into_inner()).clone()
}

/// The number a line starts with, and the one after ` of `.
fn count_of(line: &str) -> Option<(u64, u64)> {
    let (done, rest) = line.split_once(" of ")?;
    let total: String = rest.chars().take_while(char::is_ascii_digit).collect();
    Some((done.trim().parse().ok()?, total.parse().ok()?))
}

/// The number right before `word` in `line`.
fn number_before(line: &str, word: &str) -> Option<u64> {
    let before = &line[..line.find(word)?];
    let digits: String = before.trim_end().chars().rev().take_while(char::is_ascii_digit).collect();
    digits.chars().rev().collect::<String>().parse().ok()
}

/// What a line the preload printed says of its progress.
fn note(line: &str, p: &mut Progress) {
    let at = |step: usize, done: u64, total: u64, p: &mut Progress| {
        let now = Instant::now();
        if p.step != step {
            p.since = None;
            p.step_since = Some(now);
            p.changed = Some(now);
            p.activity = if step >= 2 { Activity::Building } else { Activity::None };
        }
        if p.since.is_none() && done > 0 {
            p.since = Some(now);
        }
        if (p.done, p.total) != (done, total) {
            p.changed = Some(now);
        }
        (p.step, p.done, p.total) = (step, done, total);
        // A count after "opening" or "saving" means pipelines are being made.
        if done > 0 && step >= 2 && p.activity == Activity::Opening {
            p.activity = Activity::Building;
        }
    };
    if line.contains("compile memory") {
        p.compiling = true;
    } else if line.contains("could not acquire the writer lock") {
        p.activity = Activity::LockHeld;
    } else if line.starts_with("opening the pipeline library") {
        if p.step < 3 {
            at(3, 0, 0, p);
        }
        p.activity = Activity::Opening;
    } else if line.starts_with("saving the pipeline library") {
        p.activity = Activity::Saving;
    } else if let Some(rest) = line.split_once(" shaders in the cache, file ").map(|(_, r)| r) {
        if let Some((file, files)) = count_of(rest) {
            at(1, file, files, p);
        }
    } else if line.contains(" pipelines known, ") {
        at(2, 0, number_before(line, " to make").unwrap_or(0), p);
    } else if line.starts_with("host pipeline library: making ") || line.starts_with("into the pipeline library: ") {
        at(3, 0, number_before(line, " pipelines").unwrap_or(0), p);
    } else if let Some((done, total)) = count_of(line) {
        let library = line.contains(" in the library") || line.contains(" in the pipeline library in ");
        if line.split_once(" of ").is_some_and(|(n, _)| n.bytes().all(|b| b.is_ascii_digit())) {
            at(if library { 3 } else { 2 }, done, total, p);
        }
    }
}

/// The line `warm::into_library` prints once the library is saved: `<made> of <all> in the pipeline library in <s> s`.
fn saved_line(line: &str) -> bool {
    line.split_once(" of ").is_some_and(|(n, rest)| {
        n.bytes().all(|b| b.is_ascii_digit()) && !n.is_empty() && rest.contains(" in the pipeline library in ")
    })
}

/// Where the preload stands now, as the record `DARNER_PRELOAD_RESUME` keeps (`preload_resume`).
pub(crate) fn partial() -> crate::preload_resume::Partial {
    let p = progress();
    crate::preload_resume::Partial {
        step: p.step as u8,
        done: p.done,
        total: p.total,
        finished: SAVED.load(Ordering::Relaxed),
    }
}

/// What the window says of an earlier preload that stopped: "resuming: 63,000 pipelines left".
pub(crate) fn set_resume(left: Option<crate::preload_resume::Left>) {
    let text = match left {
        Some(l) => tr_format(
            if l.files { "preload.resume_files" } else { "preload.resume_pipelines" },
            &[&grouped(l.count)],
        ),
        None => tr("preload.resume").to_owned(),
    };
    *RESUME.lock().unwrap_or_else(|e| e.into_inner()) = text;
}

/// `n` with a comma every three digits.
fn grouped(n: u64) -> String {
    let digits = n.to_string();
    let mut out = String::new();
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push(',');
        }
        out.push(c);
    }
    out
}

/// "about 32 min left" from the step's own pace, once there is enough of it to go by.
fn time_left(p: &Progress, now: Instant) -> Option<String> {
    let secs = now.duration_since(p.since?).as_secs_f64();
    if secs < 8.0 || p.done == 0 || p.total <= p.done {
        return None;
    }
    let left = secs * (p.total - p.done) as f64 / p.done as f64;
    Some(if left < 90.0 {
        tr("preload.progress.minute_left").to_owned()
    } else {
        tr_format("preload.progress.minutes_left", &[&format!("{:.0}", left / 60.0)])
    })
}

/// "7:05" or "1:02:09".
fn clock(secs: u64) -> String {
    let (h, m, s) = (secs / 3600, secs / 60 % 60, secs % 60);
    if h > 0 { format!("{h}:{m:02}:{s:02}") } else { format!("{m}:{s:02}") }
}

/// The line naming what the preload is doing, for the window; `None` when it has nothing
/// to say. After [`STILL_AFTER`] without a new count, while compiles go on, a pipeline in
/// the making is said to be slow, not stuck.
fn activity_line(p: &Progress, now: Instant) -> Option<String> {
    let still = || {
        let quiet = now.duration_since(p.changed?);
        (p.compiling && quiet >= STILL_AFTER).then_some(quiet)
    };
    Some(match p.activity {
        Activity::None => return None,
        Activity::Opening => tr("preload.activity.opening").to_owned(),
        Activity::Building => match still() {
            Some(quiet) => tr_format("preload.activity.still_working", &[&quiet.as_secs()]),
            None => tr("preload.activity.building").to_owned(),
        },
        Activity::Saving => tr("preload.activity.saving").to_owned(),
        Activity::LockHeld => tr("preload.activity.lock_held").to_owned(),
    })
}

/// The window's hint under the description: step 3's pipelines are written to the
/// library only when it finishes, unless `DARNER_PRELOAD_SAVE_EVERY` saves them on the way.
fn play_hint(p: &Progress, saves_on_the_way: bool) -> &'static str {
    if p.step == 3 && !saves_on_the_way { "preload.play_now_description_store" } else { "preload.play_now_description" }
}

/// The lines of the window for `p`: the step with the time in it, the count under the bar,
/// and what it is doing.
fn lines(p: &Progress, now: Instant) -> (String, String, String) {
    let activity = activity_line(p, now).unwrap_or_default();
    if p.step == 0 {
        return (tr("preload.progress.starting").to_owned(), tr("preload.progress.reading_cache").to_owned(), activity);
    }
    let mut step = tr_format("preload.progress.step", &[&p.step, &STEPS.len(), &tr(STEPS[p.step - 1])]);
    if let Some(began) = p.step_since {
        step = tr_format("preload.progress.step_time", &[&step, &clock(now.duration_since(began).as_secs())]);
    }
    if p.total == 0 {
        return (step, tr("preload.progress.counting").to_owned(), activity);
    }
    let what = if p.step == 1 { "preload.progress.files" } else { "preload.progress.pipelines" };
    let mut count = tr_format(
        "preload.progress.count",
        &[&grouped(p.done), &grouped(p.total), &tr(what), &(p.done * 100 / p.total)],
    );
    if let Some(left) = time_left(p, now) {
        count.push_str("  ");
        count.push_str(&left);
    }
    (step, count, activity)
}

/// Where this preload's log goes: `<home>\logs\darner-preload-<time>-<pid>.log`, the five
/// newest of those kept. `None` when the folder cannot be made (the preload then logs to
/// the console only).
fn log_path() -> Option<std::path::PathBuf> {
    const PREFIX: &str = "darner-preload-";
    let logs = crate::play::home().ok()?.join("logs");
    std::fs::create_dir_all(&logs).ok()?;
    let mut old: Vec<_> = std::fs::read_dir(&logs)
        .into_iter()
        .flatten()
        .flatten()
        .filter(|e| e.file_name().to_string_lossy().starts_with(PREFIX))
        .map(|e| (e.file_name(), e.path()))
        .collect();
    // The stamp in the name sorts by time.
    old.sort();
    for (_, gone) in old.iter().rev().skip(4) {
        let _ = std::fs::remove_file(gone);
    }
    let now = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map_or(0, |d| d.as_secs());
    Some(logs.join(format!("{PREFIX}{}-{}.log", crate::play::stamp(now), std::process::id())))
}

/// True for a stderr line the child's logger wrote (a timestamp first, maybe after colour
/// codes, or its `[log]` note): the child's own log file already has it. Anything else is
/// plain output (`Error: ...`, `Caused by:`, a panic message) that only this side can add.
fn is_logged_by_child(line: &str) -> bool {
    let mut s = line;
    // Colour codes (`ESC [ ... m`) the console layer adds on a pipe.
    while let Some(rest) = s.strip_prefix('\u{1b}') {
        match rest.find('m') {
            Some(end) => s = &rest[end + 1..],
            None => break,
        }
    }
    let s = s.trim_start();
    let b = s.as_bytes();
    let stamp = b.len() > 11
        && b[..4].iter().all(u8::is_ascii_digit)
        && b[4] == b'-'
        && b[5..7].iter().all(u8::is_ascii_digit)
        && b[7] == b'-'
        && b[8..10].iter().all(u8::is_ascii_digit)
        && b[10] == b'T';
    stamp || s.starts_with("[log] ")
}

/// Reads the child's stderr line by line: each line goes to `echo` (the console and the
/// progress), and the plain ones, once, to the log file.
fn read_stderr(err: impl std::io::Read, mut file: Option<std::fs::File>, mut echo: impl FnMut(&str)) {
    use std::io::Write;
    for line in BufReader::new(err).lines().map_while(Result::ok) {
        echo(&line);
        if !is_logged_by_child(&line)
            && let Some(file) = file.as_mut()
        {
            let _ = writeln!(file, "{line}");
        }
    }
}

/// Runs the preload of `folder` with `program` and shows its window until it ends or the
/// player chooses. Without a window (none could be made) it runs to its end as before.
pub(crate) fn run(program: &Path, folder: &Path) -> Outcome {
    *PROGRESS.lock().unwrap_or_else(|e| e.into_inner()) = Progress::NEW;
    ENDED.store(false, Ordering::Relaxed);
    SAVED.store(false, Ordering::Relaxed);
    CHOICE.store(0, Ordering::Relaxed);
    let controls = preload_gate::enabled();
    LOAD.store(preload_gate::start_percent(), Ordering::Relaxed);
    PAUSED.store(false, Ordering::Relaxed);
    // Its own log, for a player to attach; the start's log is the title's.
    let log = log_path();
    *LOG_PATH.lock().unwrap_or_else(|e| e.into_inner()) = log.as_ref().map(|p| p.display().to_string()).unwrap_or_default();
    let mut command = Command::new(program);
    // `--all`, or `--used` with DARNER_PRELOAD_EARLY_FIRST=1 (`preload_scope`).
    command.arg("preload").arg(folder).arg(crate::preload_scope::current_argument()).env_remove("DARNER_LOG_FILE");
    if let Some(log) = &log {
        command.env("DARNER_LOG_FILE", log);
    }
    if controls {
        // The window's buttons write their lines here.
        command.stdin(Stdio::piped());
    }
    // stderr too: the log lines (`compile memory`, a save skipped) come there.
    let child = command.stdout(Stdio::piped()).stderr(Stdio::piped()).spawn();
    let mut child = match child {
        Ok(child) => child,
        Err(e) => return Outcome::Finished(Err(e)),
    };
    *CONTROL.lock().unwrap_or_else(|e| e.into_inner()) = child.stdin.take();
    // The lines printed (not logged by the child) are added to the same file.
    let mut file = log.as_ref().and_then(|p| std::fs::OpenOptions::new().create(true).append(true).open(p).ok());
    let reader = child.stdout.take().map(|out| {
        std::thread::spawn(move || {
            for line in BufReader::new(out).lines().map_while(Result::ok) {
                println!("{line}");
                if let Some(file) = file.as_mut() {
                    use std::io::Write;
                    let _ = writeln!(file, "{line}");
                }
                if saved_line(&line) {
                    SAVED.store(true, Ordering::Relaxed);
                }
                note(&line, &mut PROGRESS.lock().unwrap_or_else(|e| e.into_inner()));
            }
            ENDED.store(true, Ordering::Relaxed);
        })
    });
    // The stdout thread owns `file`; the stderr thread appends through its own handle.
    let err_file = log.as_ref().and_then(|p| std::fs::OpenOptions::new().create(true).append(true).open(p).ok());
    let err_reader = child.stderr.take().map(|err| {
        std::thread::spawn(move || {
            read_stderr(err, err_file, |line| {
                eprintln!("{line}");
                note(line, &mut PROGRESS.lock().unwrap_or_else(|e| e.into_inner()));
            })
        })
    });
    window::show();
    let choice = CHOICE.load(Ordering::Relaxed);
    if choice != 0 && !ENDED.load(Ordering::Relaxed) {
        // The preload makes pipelines in processes of its own: all of them go.
        let _ = Command::new("taskkill")
            .args(["/PID", &child.id().to_string(), "/T", "/F"])
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .status();
    }
    let status = child.wait();
    if let Some(reader) = reader {
        let _ = reader.join();
    }
    if let Some(reader) = err_reader {
        let _ = reader.join();
    }
    if let Some(log) = &log {
        println!("{}", tr_format("preload.log", &[&log.display()]));
    }
    match choice {
        1 => Outcome::PlayNow,
        2 => Outcome::Quit,
        _ => Outcome::Finished(status),
    }
}

mod window {
    use super::{CHOICE, ENDED, HOVER, LOAD, Ordering, PAUSED, control, lines, preload_gate, progress};
    use crate::preload_gate::Control;
    use std::time::Instant;
    use windows_sys::Win32::Foundation::{HWND, LPARAM, LRESULT, RECT, WPARAM};
    use windows_sys::Win32::Graphics::Gdi::{
        BS_SOLID, BeginPaint, BitBlt, CreateCompatibleBitmap, CreateCompatibleDC, CreateFontW, CreatePen, CreateRoundRectRgn,
        CreateSolidBrush, DeleteDC, DeleteObject, DrawTextW, EndPaint, ExtCreatePen, FillRect, GetStockObject, HDC, HPEN,
        InvalidateRect, LOGBRUSH, LineTo, MoveToEx, NULL_PEN, PAINTSTRUCT, PS_ENDCAP_ROUND, PS_GEOMETRIC, PS_SOLID, RestoreDC,
        RoundRect, SRCCOPY, SaveDC, SelectClipRgn, SelectObject, SetBkMode, SetTextColor,
    };
    use windows_sys::Win32::System::LibraryLoader::{GetModuleHandleW, GetProcAddress, LoadLibraryW};
    use windows_sys::Win32::UI::HiDpi::GetDpiForSystem;
    use windows_sys::Win32::UI::WindowsAndMessaging::{
        AdjustWindowRect, CS_HREDRAW, CS_VREDRAW, CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW,
        GetClientRect, GetMessageW, GetSystemMetrics, IDC_ARROW, KillTimer, LoadCursorW, LoadIconW, MSG, PostQuitMessage, RegisterClassExW,
        SM_CXSCREEN, SM_CYSCREEN, SW_SHOW, SetForegroundWindow, SetTimer, ShowWindow, TranslateMessage, WM_CLOSE, WM_DESTROY,
        WM_ERASEBKGND, WM_KEYDOWN, WM_LBUTTONUP, WM_MOUSEMOVE, WM_PAINT, WM_TIMER, WNDCLASSEXW, WS_CAPTION, WS_MINIMIZEBOX,
        WS_SYSMENU,
    };

    /// The client area at 96 dots an inch.
    const SIZE: (i32, i32) = (720, 340);
    /// The panel the content sits on, inset from the window's edge.
    const INSET: i32 = 14;
    /// The ring: its centre, and the radius of the stroke's middle. The three steps' arcs
    /// run round it, starting at 12 o'clock and going clockwise.
    const RING: (i32, i32, i32) = (110, 170, 65);
    const RING_WIDTH: i32 = 10;
    /// The three steps' arcs, in order: a quarter, a quarter, a half (step 3 is the long one).
    const ARCS: [f64; 3] = [90.0, 90.0, 180.0];
    /// The text column, to the right of the ring.
    const COLUMN: (i32, i32) = (204, 688);
    /// Play now (the gradient one) and Quit (outlined), and how far the row's bottom is above
    /// the window's.
    const PLAY_BUTTON: (i32, i32) = (150, 36);
    const QUIT_WIDTH: i32 = 104;
    const BUTTON_GAP: i32 = 12;
    const ROW_BOTTOM: i32 = 52;
    /// With the controls (`DARNER_PRELOAD_CONTROLS=1`) the window is this much taller: a line
    /// with the load and a row of buttons above Play now and Quit.
    const CONTROLS_HEIGHT: i32 = 52;
    /// The load presets in percent, left to right (the last is "no limit").
    const PRESETS: [usize; 4] = [10, 50, 80, 100];
    /// What is added to the window's height below the buttons.
    fn extra() -> i32 {
        if preload_gate::enabled() { CONTROLS_HEIGHT } else { 0 }
    }
    fn height() -> i32 {
        SIZE.1 + extra()
    }
    /// Play now, at 96 dots an inch: left, top, right, bottom.
    fn play_at() -> [i32; 4] {
        let bottom = height() - ROW_BOTTOM;
        [COLUMN.1 - PLAY_BUTTON.0, bottom - PLAY_BUTTON.1, COLUMN.1, bottom]
    }
    fn quit_at() -> [i32; 4] {
        let play = play_at();
        [play[0] - BUTTON_GAP - QUIT_WIDTH, play[1], play[0] - BUTTON_GAP, play[3]]
    }
    /// The log path, in small muted text along the bottom of the column.
    fn log_at() -> [i32; 4] {
        let bottom = height() - 28;
        [COLUMN.0, bottom - 16, COLUMN.1, bottom]
    }
    /// The pause button, at the right of the preset row.
    const PAUSE: [i32; 4] = [COLUMN.1 - 110, 228, COLUMN.1, 252];
    /// Preset `i`'s button.
    fn preset(i: usize) -> [i32; 4] {
        let left = COLUMN.0 + 60 * i as i32;
        [left, 228, left + 56, 252]
    }
    /// Where the ring's stroke is, scaled for the display's dots an inch.
    fn ring_centre() -> (i32, i32, i32) {
        (scaled(RING.0), scaled(RING.1), scaled(RING.2))
    }
    const DT_LEFT: u32 = 0x0;
    const DT_CENTER: u32 = 0x1;
    const DT_VCENTER: u32 = 0x4;
    const DT_WORDBREAK: u32 = 0x10;
    const DT_SINGLELINE: u32 = 0x20;
    const DT_NOPREFIX: u32 = 0x800;
    const DT_END_ELLIPSIS: u32 = 0x8000;
    const DT_PATH_ELLIPSIS: u32 = 0x4000;
    const VK_RETURN: usize = 0x0D;

    const fn rgb(r: u32, g: u32, b: u32) -> u32 {
        r | g << 8 | b << 16
    }
    /// The launcher's palette.
    const BACK: u32 = rgb(4, 7, 11);
    const PANEL: u32 = rgb(12, 23, 34);
    const ACCENT: u32 = rgb(34, 184, 255);
    const TEXT: u32 = rgb(237, 243, 250);
    const MUTED: u32 = rgb(138, 160, 182);
    const TRACK: u32 = rgb(18, 40, 58);
    /// The ink on the gradient (Play now's label).
    const INK: u32 = BACK;
    /// The ZX icon's gradient: blue, violet, magenta, and where each sits (0 to 1).
    const STOPS: [(f32, u32); 3] = [(0.0, rgb(43, 75, 242)), (0.5, rgb(138, 43, 226)), (1.0, rgb(255, 46, 138))];

    fn wide(text: &str) -> Vec<u16> {
        text.encode_utf16().chain(std::iter::once(0)).collect()
    }

    fn dpi() -> i32 {
        // SAFETY: a plain query.
        (unsafe { GetDpiForSystem() } as i32).max(96)
    }

    fn scaled(v: i32) -> i32 {
        v * dpi() / 96
    }

    fn rect(at: [i32; 4]) -> RECT {
        RECT { left: scaled(at[0]), top: scaled(at[1]), right: scaled(at[2]), bottom: scaled(at[3]) }
    }

    /// The button at a point of the client area (pixels): 1 play now, 2 quit, 3 to 6 the load
    /// presets, 7 pause or resume, 0 none.
    fn button_at(x: i32, y: i32) -> u8 {
        let inside = |r: RECT| x >= r.left && x < r.right && y >= r.top && y < r.bottom;
        if inside(rect(play_at())) {
            1
        } else if inside(rect(quit_at())) {
            2
        } else if extra() > 0 {
            if let Some(i) = (0..PRESETS.len()).find(|&i| inside(rect(preset(i)))) {
                3 + i as u8
            } else if inside(rect(PAUSE)) {
                7
            } else {
                0
            }
        } else {
            0
        }
    }

    /// A small button (a load preset or pause): filled with the accent when `on`, outlined
    /// otherwise.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn small(dc: HDC, at: [i32; 4], label: &str, on: bool, hot: bool) {
        unsafe {
            if on {
                rounded(dc, rect(at), 8, ACCENT, 0);
                text(dc, label, at, 12, 600, INK, DT_CENTER | DT_VCENTER);
            } else {
                rounded(dc, rect(at), 8, if hot { TRACK } else { PANEL }, ACCENT);
                text(dc, label, at, 12, 400, if hot { TEXT } else { MUTED }, DT_CENTER | DT_VCENTER);
            }
        }
    }

    /// A load preset or the pause button was pressed.
    fn pressed_control(button: u8) {
        match button {
            3..=6 => control(Control::Limit(PRESETS[button as usize - 3])),
            _ if PAUSED.load(Ordering::Relaxed) => control(Control::Go),
            _ => control(Control::Pause),
        }
    }

    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn fill(dc: HDC, r: &RECT, colour: u32) {
        unsafe {
            let brush = CreateSolidBrush(colour);
            FillRect(dc, r, brush);
            DeleteObject(brush);
        }
    }

    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn text(dc: HDC, what: &str, at: [i32; 4], size: i32, weight: i32, colour: u32, format: u32) {
        unsafe {
            let face = wide(if darner_core::i18n::chinese() { "Microsoft YaHei UI" } else { "Segoe UI" });
            let font = CreateFontW(-scaled(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, face.as_ptr());
            let old = SelectObject(dc, font);
            SetTextColor(dc, colour);
            let mut r = rect(at);
            let w = wide(what);
            DrawTextW(dc, w.as_ptr(), -1, &mut r, format | DT_SINGLELINE | DT_NOPREFIX);
            SelectObject(dc, old);
            DeleteObject(font);
        }
    }

    /// A paragraph in a box, wrapped over as many lines as it needs.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn paragraph(dc: HDC, what: &str, at: [i32; 4], size: i32, weight: i32, colour: u32) {
        unsafe {
            let face = wide(if darner_core::i18n::chinese() { "Microsoft YaHei UI" } else { "Segoe UI" });
            let font = CreateFontW(-scaled(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, face.as_ptr());
            let old = SelectObject(dc, font);
            SetTextColor(dc, colour);
            let mut r = rect(at);
            let w = wide(what);
            DrawTextW(dc, w.as_ptr(), -1, &mut r, DT_LEFT | DT_WORDBREAK | DT_NOPREFIX);
            SelectObject(dc, old);
            DeleteObject(font);
        }
    }

    /// The gradient's colour at `t` (0 at the blue stop, 1 at the magenta one), lifted by
    /// `brighten` for a button under the pointer.
    fn gradient_at(t: f32, brighten: u32) -> u32 {
        let t = t.clamp(0.0, 1.0);
        let i = if t < 0.5 { 0 } else { 1 };
        let span = STOPS[i + 1].0 - STOPS[i].0;
        let local = (t - STOPS[i].0) / span;
        let (from, to) = (STOPS[i].1, STOPS[i + 1].1);
        let mix = |a: u32, b: u32| {
            let v = a as f32 + (b as f32 - a as f32) * local + brighten as f32;
            (v.round() as u32).min(255)
        };
        rgb(mix(from & 0xFF, to & 0xFF), mix(from >> 8 & 0xFF, to >> 8 & 0xFF), mix(from >> 16 & 0xFF, to >> 16 & 0xFF))
    }

    /// The gradient across `r`, left to right, as one-pixel slices (GDI has no gradient
    /// brush), filled as far as `frac`.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn gradient(dc: HDC, r: RECT, frac: f32, brighten: u32) {
        unsafe {
            let width = (r.right - r.left).max(1);
            let filled = (width as f32 * frac.clamp(0.0, 1.0)).round() as i32;
            for x in 0..filled {
                let slice = RECT { left: r.left + x, right: r.left + x + 1, ..r };
                fill(dc, &slice, gradient_at(x as f32 / width as f32, brighten));
            }
        }
    }

    /// A rounded box, filled with `colour`; `edge` of 0 for no outline.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn rounded(dc: HDC, r: RECT, radius: i32, colour: u32, edge: u32) {
        unsafe {
            let brush = CreateSolidBrush(colour);
            let old_brush = SelectObject(dc, brush);
            let pen = if edge == 0 { std::ptr::null_mut() } else { CreatePen(PS_SOLID, 1, edge) };
            let old_pen = if edge == 0 {
                SelectObject(dc, GetStockObject(NULL_PEN))
            } else {
                SelectObject(dc, pen)
            };
            RoundRect(dc, r.left, r.top, r.right, r.bottom, scaled(radius), scaled(radius));
            SelectObject(dc, old_pen);
            if edge != 0 {
                DeleteObject(pen);
            }
            SelectObject(dc, old_brush);
            DeleteObject(brush);
        }
    }

    /// Play now: the gradient, rounded, with dark ink.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn primary(dc: HDC, at: [i32; 4], label: &str, hot: bool) {
        unsafe {
            let r = rect(at);
            let region = CreateRoundRectRgn(r.left, r.top, r.right + 1, r.bottom + 1, scaled(10), scaled(10));
            if region.is_null() {
                gradient(dc, r, 1.0, 0);
            } else {
                SaveDC(dc);
                SelectClipRgn(dc, region);
                gradient(dc, r, 1.0, if hot { 24 } else { 0 });
                RestoreDC(dc, -1);
                DeleteObject(region);
            }
            text(dc, label, at, 14, 600, INK, DT_CENTER | DT_VCENTER);
        }
    }

    /// Quit: outlined, filled only under the pointer.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn outline(dc: HDC, at: [i32; 4], label: &str, hot: bool) {
        unsafe {
            rounded(dc, rect(at), 10, if hot { TRACK } else { PANEL }, ACCENT);
            text(dc, label, at, 14, 400, if hot { TEXT } else { MUTED }, DT_CENTER | DT_VCENTER);
        }
    }

    /// A point on a circle, `degrees` clockwise from 12 o'clock.
    fn point(cx: i32, cy: i32, radius: f64, degrees: f64) -> (i32, i32) {
        let angle = (degrees - 90.0).to_radians();
        ((cx as f64 + radius * angle.cos()).round() as i32, (cy as f64 + radius * angle.sin()).round() as i32)
    }

    /// A round-capped pen `width` wide, for the ring's strokes.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn stroke_pen(colour: u32, width: i32) -> HPEN {
        unsafe {
            let brush = LOGBRUSH { lbStyle: BS_SOLID, lbColor: colour, lbHatch: 0 };
            ExtCreatePen(
                (PS_GEOMETRIC | PS_SOLID | PS_ENDCAP_ROUND) as u32,
                width.max(1) as u32,
                &brush,
                0,
                std::ptr::null(),
            )
        }
    }

    /// One short line of the ring, between two angles, in `colour`.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn stroke(dc: HDC, from: (i32, i32), to: (i32, i32), colour: u32, width: i32) {
        unsafe {
            let pen = stroke_pen(colour, width);
            let old = SelectObject(dc, pen);
            MoveToEx(dc, from.0, from.1, std::ptr::null_mut());
            LineTo(dc, to.0, to.1);
            SelectObject(dc, old);
            DeleteObject(pen);
        }
    }

    /// An arc of the ring from `from` to `to` degrees, its colour walking `colour` along it
    /// (short segments, because GDI has no gradient pen).
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn arc(dc: HDC, from: f64, to: f64, colour: impl Fn(f32) -> u32) {
        unsafe {
            let sweep = to - from;
            if sweep <= 0.0 {
                return;
            }
            let (cx, cy, radius) = ring_centre();
            let width = scaled(RING_WIDTH);
            let steps = (sweep / 3.0).ceil().max(1.0) as i32;
            for i in 0..steps {
                let a = from + sweep * f64::from(i) / f64::from(steps);
                let b = from + sweep * f64::from(i + 1) / f64::from(steps);
                let t = (((a + b) / 2.0 - from) / sweep) as f32;
                stroke(
                    dc,
                    point(cx, cy, radius as f64, a),
                    point(cx, cy, radius as f64, b),
                    colour(t),
                    width,
                );
            }
        }
    }

    /// The ring: a dim track round the whole circle, then each step's arc — done ones solid
    /// accent, the one going on filled as far as it is — in the order the steps come.
    ///
    /// # Safety
    /// `dc` is a device context to draw into.
    unsafe fn ring(dc: HDC, step: usize, frac: f32) {
        unsafe {
            arc(dc, 0.0, 360.0, |_| TRACK);
            let mut start = 0.0;
            for (i, sweep) in ARCS.iter().enumerate() {
                if step > i + 1 {
                    arc(dc, start, start + sweep, |_| ACCENT);
                } else if step == i + 1 {
                    // The gradient walks the stops once round the ring: blue at 12 o'clock,
                    // violet at 6, magenta back at 12 — so each step's arc sits in its own
                    // part of it and keeps its colours as it fills.
                    let base = (start / 360.0) as f32;
                    let span = (sweep / 360.0) as f32;
                    arc(dc, start, start + sweep * f64::from(frac.clamp(0.0, 1.0)), move |t| gradient_at(base + t * span, 0));
                }
                start += sweep;
            }
        }
    }

    /// # Safety
    /// `dc` is a device context the size of the client area.
    unsafe fn paint(dc: HDC, client: &RECT) {
        let p = progress();
        let (mut step, count, activity) = lines(&p, Instant::now());
        let hint = super::play_hint(&p, crate::warm::save_every_from(std::env::var("DARNER_PRELOAD_SAVE_EVERY").ok().as_deref()).is_some());
        let log = super::LOG_PATH.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let resume = super::RESUME.lock().unwrap_or_else(|e| e.into_inner()).clone();
        if !resume.is_empty() {
            step = format!("{step}  -  {resume}");
        }
        let hover = HOVER.load(Ordering::Relaxed);
        let frac = if p.total > 0 { (p.done.min(p.total) as f32 / p.total as f32).clamp(0.0, 1.0) } else { 0.0 };
        let percent = if p.total > 0 { p.done.min(p.total) * 100 / p.total } else { 0 };
        unsafe {
            fill(dc, client, BACK);
            SetBkMode(dc, 1);
            // The panel the content sits on, framed in the project's blue.
            let frame = RECT {
                left: scaled(INSET),
                top: scaled(INSET),
                right: client.right - scaled(INSET),
                bottom: client.bottom - scaled(INSET),
            };
            rounded(dc, frame, 16, PANEL, ACCENT);
            // The ring on the left: the step number in it, the step's percentage under it.
            ring(dc, p.step, frac);
            let (cx, cy, _) = ring_centre();
            let half = scaled(70);
            let label = format!("{}/{}", p.step, ARCS.len());
            let readout = format!("{percent} %");
            text(dc, &label, [cx - half, cy - scaled(22), cx + half, cy], 18, 600, TEXT, DT_CENTER | DT_VCENTER);
            text(
                dc,
                &readout,
                [cx - half, cy + scaled(2), cx + half, cy + scaled(20)],
                11,
                400,
                MUTED,
                DT_CENTER | DT_VCENTER,
            );
            let (left, right) = COLUMN;
            text(dc, super::tr("preload.title"), [left, 36, right, 70], 24, 600, TEXT, DT_LEFT | DT_VCENTER);
            text(dc, &step, [left, 74, right, 92], 13, 400, MUTED, DT_LEFT | DT_VCENTER | DT_END_ELLIPSIS);
            text(dc, &count, [left, 97, right, 115], 14, 400, TEXT, DT_LEFT | DT_VCENTER);
            // The bar under the text, the gradient across the column.
            let bar = rect([left, 124, right, 132]);
            fill(dc, &bar, TRACK);
            gradient(dc, bar, frac, 0);
            text(dc, &activity, [left, 139, right, 155], 12, 400, MUTED, DT_LEFT | DT_VCENTER | DT_END_ELLIPSIS);
            let mut hint_text = String::from(super::tr("preload.description"));
            hint_text.push('\n');
            hint_text.push_str(super::tr(hint));
            paragraph(dc, &hint_text, [left, 160, right, 200], 12, 400, MUTED);
            if extra() > 0 {
                let (load, paused) = (LOAD.load(Ordering::Relaxed), PAUSED.load(Ordering::Relaxed));
                let now = if paused {
                    super::tr_format("preload.load_paused", &[&load])
                } else if load >= 100 {
                    super::tr("preload.load_max").to_string()
                } else {
                    super::tr_format("preload.load_now", &[&load])
                };
                text(dc, &now, [left, 204, right, 220], 12, 400, MUTED, DT_LEFT | DT_VCENTER);
                for (i, preset_load) in PRESETS.iter().enumerate() {
                    let label = if *preset_load >= 100 {
                        super::tr("preload.load_max_button").to_string()
                    } else {
                        format!("{preset_load} %")
                    };
                    small(dc, preset(i), &label, load == *preset_load, hover as usize == 3 + i);
                }
                let label = super::tr(if paused { "preload.resume_button" } else { "preload.pause" });
                small(dc, PAUSE, label, paused, hover == 7);
            }
            if !log.is_empty() {
                let shown = super::tr_format("preload.log", &[&log]);
                text(dc, &shown, log_at(), 11, 400, MUTED, DT_LEFT | DT_VCENTER | DT_PATH_ELLIPSIS);
            }
            outline(dc, quit_at(), super::tr("preload.quit"), hover == 2);
            primary(dc, play_at(), super::tr("preload.play_now"), hover == 1);
        }
    }

    unsafe extern "system" fn proc(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
        let point = || ((lparam & 0xFFFF) as i16 as i32, (lparam >> 16 & 0xFFFF) as i16 as i32);
        unsafe {
            match message {
                WM_ERASEBKGND => return 1,
                WM_PAINT => {
                    let mut ps: PAINTSTRUCT = std::mem::zeroed();
                    let dc = BeginPaint(hwnd, &mut ps);
                    let mut client: RECT = std::mem::zeroed();
                    GetClientRect(hwnd, &mut client);
                    // Drawn off screen and copied over, so nothing flickers.
                    let mem = CreateCompatibleDC(dc);
                    let bitmap = CreateCompatibleBitmap(dc, client.right, client.bottom);
                    let old = SelectObject(mem, bitmap);
                    paint(mem, &client);
                    BitBlt(dc, 0, 0, client.right, client.bottom, mem, 0, 0, SRCCOPY);
                    SelectObject(mem, old);
                    DeleteObject(bitmap);
                    DeleteDC(mem);
                    EndPaint(hwnd, &ps);
                    return 0;
                }
                WM_TIMER => {
                    if ENDED.load(Ordering::Relaxed) {
                        DestroyWindow(hwnd);
                    } else {
                        InvalidateRect(hwnd, std::ptr::null(), 0);
                    }
                    return 0;
                }
                WM_MOUSEMOVE => {
                    let (x, y) = point();
                    let over = button_at(x, y);
                    if HOVER.swap(over, Ordering::Relaxed) != over {
                        InvalidateRect(hwnd, std::ptr::null(), 0);
                    }
                    return 0;
                }
                WM_LBUTTONUP => {
                    let (x, y) = point();
                    let pressed = button_at(x, y);
                    if pressed >= 3 {
                        // A load preset or pause: the window stays.
                        pressed_control(pressed);
                        InvalidateRect(hwnd, std::ptr::null(), 0);
                    } else if pressed != 0 {
                        CHOICE.store(pressed, Ordering::Relaxed);
                        DestroyWindow(hwnd);
                    }
                    return 0;
                }
                WM_KEYDOWN if wparam == VK_RETURN => {
                    CHOICE.store(1, Ordering::Relaxed);
                    DestroyWindow(hwnd);
                    return 0;
                }
                WM_CLOSE => {
                    CHOICE.store(2, Ordering::Relaxed);
                    DestroyWindow(hwnd);
                    return 0;
                }
                WM_DESTROY => {
                    KillTimer(hwnd, 1);
                    PostQuitMessage(0);
                    return 0;
                }
                _ => {}
            }
            DefWindowProcW(hwnd, message, wparam, lparam)
        }
    }

    /// The title bar in the window's own colours, as the launcher has it: dark mode, the
    /// caption `#04070B`, the text `#EDF3FA`.
    ///
    /// `dwmapi.dll` is found by hand, so nothing depends on it at load time: an older Windows
    /// refuses the attributes (each on its own) and a Windows without the library keeps its own
    /// title bar. None of it can fail the window.
    ///
    /// # Safety
    /// `hwnd` is a window of ours.
    unsafe fn dark_title(hwnd: HWND) {
        unsafe {
            let library = wide("dwmapi.dll");
            let module = LoadLibraryW(library.as_ptr());
            if module.is_null() {
                return;
            }
            let Some(set) = GetProcAddress(module, b"DwmSetWindowAttribute\0".as_ptr()) else { return };
            let set: unsafe extern "system" fn(HWND, u32, *const std::ffi::c_void, u32) -> i32 = std::mem::transmute(set);
            // DWMWA_USE_IMMERSIVE_DARK_MODE (20).
            let dark: i32 = 1;
            let _ = set(hwnd, 20, (&dark as *const i32).cast(), size_of::<i32>() as u32);
            // DWMWA_CAPTION_COLOR (35): #04070B.
            let caption: u32 = BACK;
            let _ = set(hwnd, 35, (&caption as *const u32).cast(), size_of::<u32>() as u32);
            // DWMWA_TEXT_COLOR (36): #EDF3FA.
            let text: u32 = TEXT;
            let _ = set(hwnd, 36, (&text as *const u32).cast(), size_of::<u32>() as u32);
        }
    }

    /// Shows the window and returns once it is gone: the preload ended, or a choice was made.
    /// Without a window it waits for the preload's end.
    pub(super) fn show() {
        // SAFETY: a window of our own class on this thread, with its message loop.
        let made = unsafe {
            let instance = GetModuleHandleW(std::ptr::null());
            let class = wide("DarnerPreload");
            let wc = WNDCLASSEXW {
                cbSize: size_of::<WNDCLASSEXW>() as u32,
                style: CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc: Some(proc),
                hInstance: instance,
                hCursor: LoadCursorW(std::ptr::null_mut(), IDC_ARROW),
                // The program's own icon (the first in its resources, `build.rs`).
                hIcon: LoadIconW(instance, std::ptr::without_provenance(1)),
                lpszClassName: class.as_ptr(),
                ..std::mem::zeroed()
            };
            RegisterClassExW(&wc);
            let style = WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
            let mut r = RECT { left: 0, top: 0, right: scaled(SIZE.0), bottom: scaled(SIZE.1 + extra()) };
            AdjustWindowRect(&mut r, style, 0);
            let (w, h) = (r.right - r.left, r.bottom - r.top);
            let (x, y) = ((GetSystemMetrics(SM_CXSCREEN) - w) / 2, (GetSystemMetrics(SM_CYSCREEN) - h) / 2);
            let title = wide("ZeeX");
            let hwnd = CreateWindowExW(
                0,
                class.as_ptr(),
                title.as_ptr(),
                style,
                x.max(0),
                y.max(0),
                w,
                h,
                std::ptr::null_mut(),
                std::ptr::null_mut(),
                instance,
                std::ptr::null(),
            );
            if hwnd.is_null() {
                println!("(The preload's window could not be made: {}. It goes on here.)", std::io::Error::last_os_error());
            }
            if !hwnd.is_null() {
                dark_title(hwnd);
                SetTimer(hwnd, 1, 250, None);
                ShowWindow(hwnd, SW_SHOW);
                SetForegroundWindow(hwnd);
                let mut msg: MSG = std::mem::zeroed();
                while GetMessageW(&mut msg, std::ptr::null_mut(), 0, 0) > 0 {
                    TranslateMessage(&msg);
                    DispatchMessageW(&msg);
                }
            }
            !hwnd.is_null()
        };
        if !made {
            while !ENDED.load(Ordering::Relaxed) {
                std::thread::sleep(std::time::Duration::from_millis(200));
            }
        }
    }

    #[cfg(test)]
    mod tests {
        use super::*;

        #[test]
        fn the_gradient_walks_the_icons_three_stops() {
            assert_eq!(gradient_at(0.0, 0), STOPS[0].1);
            assert_eq!(gradient_at(0.5, 0), STOPS[1].1);
            assert_eq!(gradient_at(1.0, 0), STOPS[2].1);
            // between the stops, one channel keeps its place and the others move
            let quarter = gradient_at(0.25, 0);
            let three_quarters = gradient_at(0.75, 0);
            assert_ne!(quarter, three_quarters);
            assert_eq!(quarter >> 8 & 0xFF, 59);
            // a hover only brightens
            assert!(gradient_at(0.5, 24) > gradient_at(0.5, 0));
        }

        #[test]
        fn the_three_arcs_are_a_quarter_a_quarter_and_a_half() {
            assert_eq!(ARCS, [90.0, 90.0, 180.0]);
            assert_eq!(ARCS.iter().sum::<f64>(), 360.0);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn after(lines_in: &[&str]) -> Progress {
        let mut p = Progress::NEW;
        for line in lines_in {
            note(line, &mut p);
        }
        p
    }

    #[test]
    fn the_childs_plain_error_lines_reach_the_log_once_and_its_logged_lines_do_not_repeat() {
        let path = std::env::temp_dir().join(format!("darner-preload-ui-test-{}.log", std::process::id()));
        let _ = std::fs::remove_file(&path);
        std::fs::write(&path, "2026-12-04T10:00:00.000000Z  INFO darner: hello\n").unwrap();
        let file = std::fs::OpenOptions::new().append(true).open(&path).unwrap();
        let err = "2026-12-04T10:00:00.000000Z  INFO darner: hello\n\
                   \x1b[2m2026-12-04T10:00:01Z\x1b[0m  WARN x: y\n\
                   Error: creating C:/cache/shaders\n\
                   \n\
                   Caused by:\n    \
                   Cannot create a file when that file already exists. (os error 183)\n";
        let mut echoed = 0;
        read_stderr(err.as_bytes(), Some(file), |_| echoed += 1);
        assert_eq!(echoed, 6);
        let log = std::fs::read_to_string(&path).unwrap();
        let _ = std::fs::remove_file(&path);
        assert_eq!(log.matches("Error: creating C:/cache/shaders").count(), 1);
        assert_eq!(log.matches("(os error 183)").count(), 1);
        assert_eq!(log.matches("Caused by:").count(), 1);
        assert_eq!(log.matches("INFO darner: hello").count(), 1);
        assert_eq!(log.matches("WARN x: y").count(), 0);
    }

    #[test]
    fn only_the_librarys_last_line_says_it_was_saved() {
        assert!(saved_line("5595 of 5595 in the pipeline library in 212 s"));
        assert!(!saved_line("1000 of 5595 in the library, 12 s"));
        assert!(!saved_line("3000 of 62500, 95 s"));
        assert!(!saved_line("into the pipeline library: 5595 pipelines (loading and slow ones), 8 threads"));
    }

    #[test]
    fn a_file_start_line_with_no_shaders_yet_moves_the_window_to_step_one() {
        let line = crate::translate::progress_line(0, (19, 35, 1_000, 3_760), 9.0);
        let p = after(&[&line]);
        assert_eq!((p.step, p.done, p.total), (1, 19, 35));
    }

    #[test]
    fn the_preloads_lines_are_read_as_steps_and_counts() {
        let p = after(&["25000 shaders in the cache, file 812 of 2410 (33 %, 41 % of bytes), 173 s"]);
        assert_eq!((p.step, p.done, p.total), (1, 812, 2410));
        let known = "83559 pipelines known, 83559 to warm, named in 2.1 s (12 have no host pipeline here); 21000 made before by what is in them (marks, on RTX), 40 the same as another, 3 bad; 62500 to make, 10 processes";
        let p = after(&[known]);
        assert_eq!((p.step, p.done, p.total), (2, 0, 62500));
        let p = after(&[known, "3000 of 62500, 95 s"]);
        assert_eq!((p.step, p.done, p.total), (2, 3000, 62500));
        let p = after(&[known, "3000 of 62500, 95 s", "into the pipeline library: 5595 pipelines (loading and slow ones), 8 threads", "1000 of 5595 in the library, 12 s"]);
        assert_eq!((p.step, p.done, p.total), (3, 1000, 5595));
        // other lines change nothing
        let p = after(&[known, "pipeline 12 abc: the driver refused it", "every pipeline to make answered after 1 rounds"]);
        assert_eq!((p.step, p.done, p.total), (2, 0, 62500));
    }

    #[test]
    fn the_window_says_how_far_and_how_long() {
        assert_eq!(grouped(83559), "83,559");
        assert_eq!(grouped(999), "999");
        assert_eq!(grouped(1000000), "1,000,000");
        let now = Instant::now();
        let p = Progress::NEW;
        assert_eq!(lines(&p, now).0, "Getting started");
        let since = now.checked_sub(std::time::Duration::from_secs(600));
        let p = Progress { step: 2, done: 21000, total: 84000, since, ..Progress::NEW };
        let (step, count, _) = lines(&p, now);
        assert_eq!(step, "Step 2 of 3: Building pipelines");
        assert_eq!(count, "21,000 of 84,000 pipelines  (25 %)  about 30 min left");
        // too early to say
        let p = Progress { step: 2, done: 100, total: 84000, since: now.checked_sub(Duration::from_secs(2)), ..Progress::NEW };
        assert_eq!(lines(&p, now).1, "100 of 84,000 pipelines  (0 %)");
    }

    #[test]
    fn the_step_has_its_time_and_the_activity_its_line() {
        assert_eq!(clock(5), "0:05");
        assert_eq!(clock(725), "12:05");
        assert_eq!(clock(3729), "1:02:09");
        let now = Instant::now();
        let ago = |s: u64| now.checked_sub(Duration::from_secs(s));
        let p = Progress { step: 3, total: 822, step_since: ago(125), changed: ago(125), activity: Activity::Building, ..Progress::NEW };
        let (step, count, activity) = lines(&p, now);
        assert_eq!(step, "Step 3 of 3: Storing them for loading  (2:05 in this step)");
        assert_eq!(count, "0 of 822 pipelines  (0 %)");
        assert_eq!(activity, "Making pipelines. A slow one can take seconds.");
    }

    #[test]
    fn what_the_last_line_said_is_the_activity() {
        let known = "into the pipeline library: 822 pipelines (loading and slow ones), 8 threads";
        let p = after(&[known]);
        assert_eq!((p.step, p.activity), (3, Activity::Building));
        let p = after(&[known, "opening the pipeline library"]);
        assert_eq!(p.activity, Activity::Opening);
        // the first count means it is making them
        let p = after(&[known, "opening the pipeline library", "5 of 822 in the library, 3 s"]);
        assert_eq!((p.done, p.activity), (5, Activity::Building));
        let p = after(&[known, "822 of 822 in the library, 90 s", "saving the pipeline library"]);
        assert_eq!(p.activity, Activity::Saving);
        // the library's own warning, from stderr
        let warn = "2026-12-04T10:00:00Z  WARN darner_gpu::pipeline::library: host pipeline library not saved this time: could not acquire the writer lock";
        let p = after(&[known, warn]);
        assert_eq!(p.activity, Activity::LockHeld);
        // the end line is still step 3
        let p = after(&[known, "822 of 822 in the pipeline library in 95 s"]);
        assert_eq!((p.step, p.done, p.total), (3, 822, 822));
        // an opening line first (the preload can say it before the count line): step 3
        let p = after(&["opening the pipeline library"]);
        assert_eq!((p.step, p.activity), (3, Activity::Opening));
    }

    #[test]
    fn a_count_standing_still_is_said_to_be_work_only_while_compiles_go_on() {
        let now = Instant::now();
        let ago = |s: u64| now.checked_sub(Duration::from_secs(s));
        let mut p = Progress { step: 3, done: 3, total: 822, changed: ago(90), activity: Activity::Building, ..Progress::NEW };
        assert_eq!(activity_line(&p, now).unwrap(), "Making pipelines. A slow one can take seconds.");
        note("2026-12-04T10:00:00Z  INFO darner_gpu::compilemem: compile memory: process 900 MB private", &mut p);
        assert!(p.compiling);
        assert_eq!(activity_line(&p, now).unwrap(), "Still working: no new count for 90 s. Large pipelines take a while.");
        // under a minute: the plain line
        p.changed = ago(59);
        assert_eq!(activity_line(&p, now).unwrap(), "Making pipelines. A slow one can take seconds.");
        assert_eq!(activity_line(&Progress::NEW, now), None);
    }

    #[test]
    fn the_play_now_hint_is_true_for_step_three() {
        let p = Progress { step: 3, ..Progress::NEW };
        assert_eq!(play_hint(&p, false), "preload.play_now_description_store");
        assert_eq!(play_hint(&p, true), "preload.play_now_description");
        assert_eq!(play_hint(&Progress { step: 2, ..Progress::NEW }, false), "preload.play_now_description");
    }
}

#[cfg(test)]
mod demo {
    use super::*;

    /// `DARNER_PRELOAD_DEMO=<seconds>`: the window with a count that moves, to look at it.
    /// `DARNER_PRELOAD_DEMO_STEP`, `_DONE` and `_TOTAL` show another step and count.
    #[test]
    #[ignore = "opens a window; run with DARNER_PRELOAD_DEMO"]
    fn the_window_for_a_look() {
        let Some(secs) = std::env::var("DARNER_PRELOAD_DEMO").ok().and_then(|v| v.parse::<u64>().ok()) else { return };
        let number = |name: &str, fallback: u64| std::env::var(name).ok().and_then(|v| v.parse::<u64>().ok()).unwrap_or(fallback);
        let (step, done, total) = (
            number("DARNER_PRELOAD_DEMO_STEP", 2) as usize,
            number("DARNER_PRELOAD_DEMO_DONE", 21000),
            number("DARNER_PRELOAD_DEMO_TOTAL", 83559),
        );
        ENDED.store(false, Ordering::Relaxed);
        *PROGRESS.lock().unwrap() = Progress {
            step,
            done,
            total,
            since: Instant::now().checked_sub(std::time::Duration::from_secs(640)),
            step_since: Instant::now().checked_sub(std::time::Duration::from_secs(754)),
            activity: if step >= 2 { Activity::Building } else { Activity::None },
            ..Progress::NEW
        };
        std::thread::spawn(move || {
            for _ in 0..secs * 4 {
                std::thread::sleep(std::time::Duration::from_millis(250));
                PROGRESS.lock().unwrap().done += 40;
            }
            ENDED.store(true, Ordering::Relaxed);
        });
        window::show();
    }
}
