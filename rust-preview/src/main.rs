#![windows_subsystem = "windows"]
#![allow(unsafe_op_in_unsafe_fn)]

use std::{
    cell::RefCell, ffi::c_void, os::windows::process::CommandExt,
    path::PathBuf, process::Command, ptr::null_mut, sync::mpsc,
};

type Handle = *mut c_void;
const LOAD_ID: usize = 1;
const WM_CREATE: u32 = 1;
const WM_DESTROY: u32 = 2;
const WM_SIZE: u32 = 5;
const WM_COMMAND: u32 = 0x111;
const WM_TIMER: u32 = 0x113;
const WM_CTLCOLORLISTBOX: u32 = 0x134;
const WM_CTLCOLORSTATIC: u32 = 0x138;
const WS_CHILD: u32 = 0x40000000;
const WS_VISIBLE: u32 = 0x10000000;
const WS_TABSTOP: u32 = 0x10000;
const WS_VSCROLL: u32 = 0x200000;
const BACK: u32 = rgb(6, 24, 45);
const PANEL: u32 = rgb(9, 39, 67);
const TEXT: u32 = rgb(227, 247, 255);
const ACCENT: u32 = rgb(46, 209, 250);
const fn rgb(r: u32, g: u32, b: u32) -> u32 { r | g << 8 | b << 16 }

#[repr(C)]
struct Rect { left: i32, top: i32, right: i32, bottom: i32 }
#[repr(C)]
struct Point { x: i32, y: i32 }
#[repr(C)]
struct Message { window: Handle, message: u32, w: usize, l: isize, time: u32, point: Point, private: u32 }
#[repr(C)]
struct WindowClass {
    style: u32, handler: Option<unsafe extern "system" fn(Handle, u32, usize, isize) -> isize>,
    cls_extra: i32, wnd_extra: i32, instance: Handle, icon: Handle, cursor: Handle,
    background: Handle, menu: *const u16, name: *const u16,
}

#[link(name = "user32")]
unsafe extern "system" {
    fn RegisterClassW(class: *const WindowClass) -> u16;
    fn CreateWindowExW(ex: u32, class: *const u16, name: *const u16, style: u32,
        x: i32, y: i32, width: i32, height: i32, parent: Handle, menu: Handle, instance: Handle, param: Handle) -> Handle;
    fn DefWindowProcW(window: Handle, msg: u32, w: usize, l: isize) -> isize;
    fn LoadCursorW(instance: Handle, id: *const u16) -> Handle;
    fn ShowWindow(window: Handle, mode: i32) -> i32;
    fn PostQuitMessage(code: i32);
    fn GetMessageW(message: *mut Message, window: Handle, min: u32, max: u32) -> i32;
    fn TranslateMessage(message: *const Message) -> i32;
    fn DispatchMessageW(message: *const Message) -> isize;
    fn GetClientRect(window: Handle, rect: *mut Rect) -> i32;
    fn MoveWindow(window: Handle, x: i32, y: i32, width: i32, height: i32, repaint: i32) -> i32;
    fn SetWindowTextW(window: Handle, text: *const u16) -> i32;
    fn SendMessageW(window: Handle, msg: u32, w: usize, l: isize) -> isize;
    fn EnableWindow(window: Handle, enabled: i32) -> i32;
    fn SetTimer(window: Handle, id: usize, delay: u32, callback: *const c_void) -> usize;
    fn KillTimer(window: Handle, id: usize) -> i32;
}
#[link(name = "gdi32")]
unsafe extern "system" {
    fn CreateSolidBrush(color: u32) -> Handle;
    fn SetTextColor(dc: Handle, color: u32) -> u32;
    fn SetBkColor(dc: Handle, color: u32) -> u32;
    fn GetStockObject(index: i32) -> Handle;
    fn DeleteObject(object: Handle) -> i32;
}
#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetModuleHandleW(name: *const u16) -> Handle;
    fn MultiByteToWideChar(cp: u32, flags: u32, source: *const u8, size: i32, dest: *mut u16, count: i32) -> i32;
}

fn wide(text: &str) -> Vec<u16> { text.encode_utf16().chain([0]).collect() }

struct Task { name: String, state: String, next_run: String }
struct View {
    heading: Handle, button: Handle, columns: Handle, list: Handle, status: Handle,
    background: Handle, panel: Handle, pending: Option<mpsc::Receiver<Result<Vec<Task>, String>>>,
}
thread_local! { static VIEW: RefCell<Option<View>> = const { RefCell::new(None) }; }

fn query_tasks() -> Result<Vec<Task>, String> {
    let windir = std::env::var_os("SystemRoot").map(PathBuf::from).ok_or("Windows-Ordner fehlt.")?;
    let output = Command::new(windir.join("System32").join("schtasks.exe"))
        .args(["/Query", "/FO", "CSV", "/NH"]).creation_flags(0x0800_0000)
        .output().map_err(|e| format!("Aufgabenplanung nicht erreichbar: {e}"))?;
    if !output.status.success() { return Err("Windows hat die Abfrage der Aufgaben abgelehnt.".into()); }
    let text = decode_console(&output.stdout);
    let mut tasks: Vec<Task> = text.lines().filter_map(|line| {
        let fields = csv_record(line)?;
        if fields.len() != 3 || !fields[0].starts_with('\\') { return None; }
        Some(Task { name: fields[0].clone(), next_run: fields[1].clone(), state: fields[2].clone() })
    }).collect();
    if tasks.is_empty() && !text.trim().is_empty() {
        return Err("Die Aufgabenausgabe konnte nicht gelesen werden.".into());
    }
    tasks.sort_by_cached_key(|task| task.name.to_lowercase());
    Ok(tasks)
}

fn decode_console(bytes: &[u8]) -> String {
    if let Some(raw) = bytes.strip_prefix(&[0xFF, 0xFE]) {
        return String::from_utf16_lossy(&raw.chunks_exact(2).map(|p| u16::from_le_bytes([p[0], p[1]])).collect::<Vec<_>>());
    }
    if let Ok(text) = std::str::from_utf8(bytes) { return text.trim_start_matches('\u{feff}').to_owned(); }
    let Ok(size) = i32::try_from(bytes.len()) else { return String::new(); };
    unsafe {
        // CP_OEMCP is the Windows OEM code page used by legacy console tools.
        let count = MultiByteToWideChar(1, 0, bytes.as_ptr(), size, null_mut(), 0);
        if count <= 0 { return String::from_utf8_lossy(bytes).into_owned(); }
        let mut data = vec![0; count as usize];
        let written = MultiByteToWideChar(1, 0, bytes.as_ptr(), size, data.as_mut_ptr(), count);
        String::from_utf16_lossy(&data[..written.max(0) as usize])
    }
}

fn csv_record(line: &str) -> Option<Vec<String>> {
    let mut chars = line.trim().chars().peekable();
    let mut fields = Vec::new();
    while chars.peek().is_some() {
        if chars.next()? != '"' { return None; }
        let mut field = String::new();
        loop {
            let ch = chars.next()?;
            if ch == '"' {
                if chars.peek() == Some(&'"') { chars.next(); }
                else { break; }
            }
            field.push(ch);
        }
        fields.push(field);
        match chars.next() { Some(',') => {}, None => break, _ => return None }
    }
    Some(fields)
}

unsafe fn control(parent: Handle, class: &str, title: &str, style: u32, id: usize, font: usize) -> Handle {
    let handle = CreateWindowExW(0, wide(class).as_ptr(), wide(title).as_ptr(), WS_CHILD | WS_VISIBLE | style,
        0, 0, 0, 0, parent, id as Handle, GetModuleHandleW(std::ptr::null()), null_mut());
    SendMessageW(handle, 0x30, GetStockObject(font as i32) as usize, 1);
    handle
}

unsafe fn start_query(window: Handle, view: &mut View) {
    if view.pending.is_some() { return; }
    SetWindowTextW(view.status, wide("Windows-Aufgaben werden gelesen …").as_ptr());
    EnableWindow(view.button, 0);
    let (sender, receiver) = mpsc::channel();
    view.pending = Some(receiver);
    std::thread::spawn(move || { let _ = sender.send(query_tasks()); });
    SetTimer(window, 1, 100, std::ptr::null());
}

fn shorten(text: &str, width: usize) -> String {
    if text.chars().count() <= width { return text.to_owned(); }
    text.chars().take(width - 1).chain(['…']).collect()
}

unsafe extern "system" fn handler(window: Handle, msg: u32, w: usize, l: isize) -> isize {
    match msg {
        WM_CREATE => {
            let view = View {
                heading: control(window, "STATIC", "POWERLEITSTAND PRO    |    RUST TEST-BETA", 0, 0, 17),
                button: control(window, "BUTTON", "Neu laden", WS_TABSTOP, LOAD_ID, 17),
                columns: control(window, "STATIC", &format!("{:<47} {:<18} {}", "Aufgabe", "Status", "Nächster Lauf"), 0, 0, 16),
                list: control(window, "LISTBOX", "", WS_TABSTOP | WS_VSCROLL | 1 | 0x100, 2, 16),
                status: control(window, "STATIC", "Geplante Aufgaben · Nur Ansicht", 0, 0, 17),
                background: CreateSolidBrush(BACK), panel: CreateSolidBrush(PANEL), pending: None,
            };
            VIEW.with(|current| { let mut view = view; start_query(window, &mut view); *current.borrow_mut() = Some(view); });
            0
        }
        WM_SIZE => {
            VIEW.with(|current| {
                if let Some(view) = current.borrow().as_ref() {
                    let mut area = Rect { left: 0, top: 0, right: 0, bottom: 0 };
                    GetClientRect(window, &mut area);
                    let width = (area.right - 32).max(0);
                    MoveWindow(view.heading, 16, 16, (width - 100).max(0), 26, 1);
                    MoveWindow(view.button, (area.right - 106).max(16), 10, 90, 29, 1);
                    MoveWindow(view.columns, 20, 54, width, 22, 1);
                    MoveWindow(view.list, 16, 78, width, (area.bottom - 116).max(0), 1);
                    MoveWindow(view.status, 16, (area.bottom - 27).max(0), width, 19, 1);
                }
            });
            0
        }
        WM_COMMAND if w & 0xFFFF == LOAD_ID => {
            VIEW.with(|current| if let Some(view) = current.borrow_mut().as_mut() { start_query(window, view); });
            0
        }
        WM_TIMER => {
            VIEW.with(|current| {
                let mut current = current.borrow_mut();
                let Some(view) = current.as_mut() else { return; };
                let Some(receiver) = &view.pending else { return; };
                let result = match receiver.try_recv() {
                    Ok(result) => result,
                    Err(mpsc::TryRecvError::Empty) => return,
                    Err(mpsc::TryRecvError::Disconnected) => Err("Abfrage wurde beendet.".into()),
                };
                view.pending = None;
                KillTimer(window, 1);
                SendMessageW(view.list, 0x184, 0, 0);
                let caption = match result {
                    Ok(tasks) => {
                        for task in &tasks {
                            let row = format!("{:<47} {:<18} {}", shorten(&task.name, 46), shorten(&task.state, 17), task.next_run);
                            SendMessageW(view.list, 0x180, 0, wide(&row).as_ptr() as isize);
                        }
                        format!("{} Aufgaben · Nur Ansicht", tasks.len())
                    }
                    Err(error) => error,
                };
                SetWindowTextW(view.status, wide(&caption).as_ptr());
                EnableWindow(view.button, 1);
            });
            0
        }
        WM_CTLCOLORSTATIC | WM_CTLCOLORLISTBOX => {
            VIEW.with(|current| {
                if let Ok(current) = current.try_borrow() {
                    if let Some(view) = current.as_ref() {
                        let list = msg == WM_CTLCOLORLISTBOX;
                        SetTextColor(w as Handle, if list { TEXT } else { ACCENT });
                        SetBkColor(w as Handle, if list { PANEL } else { BACK });
                        return if list { view.panel } else { view.background } as isize;
                    }
                }
                DefWindowProcW(window, msg, w, l)
            })
        }
        WM_DESTROY => {
            VIEW.with(|current| if let Some(view) = current.borrow_mut().take() {
                DeleteObject(view.background); DeleteObject(view.panel);
            });
            PostQuitMessage(0);
            0
        }
        _ => DefWindowProcW(window, msg, w, l),
    }
}

fn main() {
    if std::env::args().skip(1).any(|arg| arg == "--check-tasks") {
        std::process::exit(match query_tasks() { Ok(tasks) if !tasks.is_empty() => 0, _ => 1 });
    }
    unsafe {
        let class_name = wide("PowerLeitstandRustPreview");
        let instance = GetModuleHandleW(std::ptr::null());
        let background = CreateSolidBrush(BACK);
        let class = WindowClass { style: 3, handler: Some(handler), cls_extra: 0, wnd_extra: 0,
            instance, icon: null_mut(), cursor: LoadCursorW(null_mut(), 32512 as *const u16),
            background, menu: std::ptr::null(), name: class_name.as_ptr() };
        if RegisterClassW(&class) == 0 { std::process::exit(1); }
        let window = CreateWindowExW(0, class_name.as_ptr(), wide("PowerLeitstand PRO · Rust Test-Beta").as_ptr(),
            0x00CF0000, i32::MIN, i32::MIN, 900, 520, null_mut(), null_mut(), instance, null_mut());
        if window.is_null() { std::process::exit(1); }
        ShowWindow(window, 5);
        let mut message: Message = std::mem::zeroed();
        while GetMessageW(&mut message, null_mut(), 0, 0) > 0 {
            TranslateMessage(&message); DispatchMessageW(&message);
        }
    }
}
