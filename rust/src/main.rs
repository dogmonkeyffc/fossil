#![windows_subsystem = "windows"]
mod desktop;
mod gesture;
mod gpu;
mod model;
mod monitor;
mod paint;
mod panels;
mod shell;
mod ui;
use desktop::*;
use model::*;
use shell::*;
use std::{
    cell::RefCell,
    collections::{HashMap, HashSet, VecDeque},
    fs,
    path::PathBuf,
    ptr::{null, null_mut},
    sync::{
        Arc,
        atomic::{AtomicU32, Ordering},
        mpsc::{self, Receiver, Sender},
    },
    time::{Duration, Instant},
};
use ui::{
    Action as A, Data,
    Page::{self, *},
    View,
};
use windows_sys::Win32::{
    Foundation::*,
    Networking::WinInet::InternetGetConnectedState,
    System::LibraryLoader::*,
    UI::{
        HiDpi::*,
        Input::KeyboardAndMouse::*,
        Shell::{DragAcceptFiles, DragFinish, DragQueryFileW},
        WindowsAndMessaging::*,
    },
};

const TICK: usize = 1;
const FRAME: usize = 2;
const SETTLE: usize = 3;
const DATA: u32 = WM_APP + 33;
type Event = (HWND, u32, WPARAM, LPARAM);
thread_local! {static EVENTS:RefCell<VecDeque<Event>>=RefCell::new(VecDeque::new());}
unsafe extern "system" fn proc(h: HWND, m: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    unsafe {
        match m {
            0x245..=0x247 => {
                let delta = gesture::input(h, w as u32 & 0xffff, m == 0x247);
                if delta != 0 {
                    PostMessageW(h, REFIT, (delta + 1) as usize, 0);
                }
            }
            WM_ERASEBKGND => return 1,
            WM_MOUSEACTIVATE if GetWindowLongW(h, GWL_EXSTYLE) as u32 & WS_EX_NOACTIVATE != 0 => {
                return MA_NOACTIVATE as _;
            }
            WM_QUERYENDSESSION => return 1,
            WM_DPICHANGED
            | WM_DISPLAYCHANGE
            | WM_TIMER
            | WM_CLOSE
            | WM_MOUSEWHEEL
            | WM_MOUSEHWHEEL
            | WM_MOUSEMOVE
            | WM_LBUTTONUP
            | WM_LBUTTONDOWN
            | WM_RBUTTONUP
            | WM_KEYDOWN
            | WM_CHAR
            | WM_KILLFOCUS
            | WM_DROPFILES
            | WM_WTSSESSION_CHANGE
            | WM_POWERBROADCAST
            | WM_ENDSESSION
            | 0x2a3
            | APPBAR
            | WINKEY
            | REFIT
            | SYNC
            | DATA
            | 0xc000..=0xffff => {
                EVENTS.with_borrow_mut(|q| q.push_back((h, m, w, l)));
                if m == WM_POWERBROADCAST {
                    return 1;
                }
                if m < 0xc000 {
                    return 0;
                }
            }
            _ => {}
        }
        DefWindowProcW(h, m, w, l)
    }
}
fn window(title: &str, bar: bool) -> HWND {
    unsafe {
        let style = WS_EX_TOOLWINDOW
            | WS_EX_LAYERED
            | if bar {
                WS_EX_TOPMOST | WS_EX_NOACTIVATE
            } else {
                0
            };
        CreateWindowExW(
            style,
            wide("FossilRustDock").as_ptr(),
            wide(title).as_ptr(),
            WS_POPUP,
            0,
            0,
            1,
            1,
            null_mut(),
            null_mut(),
            GetModuleHandleW(null()),
            null(),
        )
    }
}
fn send(h: usize) {
    unsafe {
        PostMessageW(h as HWND, DATA, 0, 0);
    }
}
fn menu(h: HWND, labels: &[String]) -> Option<usize> {
    unsafe {
        if labels.is_empty() {
            return None;
        }
        let m = CreatePopupMenu();
        for (i, name) in labels.iter().enumerate() {
            AppendMenuW(m, MF_STRING, i + 1, wide(&name.replace('&', "&&")).as_ptr());
        }
        let mut p = POINT::default();
        GetCursorPos(&mut p);
        SetForegroundWindow(h);
        let chosen = TrackPopupMenu(m, TPM_RETURNCMD | TPM_RIGHTBUTTON, p.x, p.y, 0, h, null());
        DestroyMenu(m);
        PostMessageW(h, WM_NULL, 0, 0);
        (chosen as usize).checked_sub(1)
    }
}
fn send_key(key: u8) {
    unsafe {
        if key == 78 {
            keybd_event(91, 0, 0, 0)
        }
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, KEYEVENTF_KEYUP, 0);
        if key == 78 {
            keybd_event(91, 0, KEYEVENTF_KEYUP, 0)
        }
    }
}
enum Update {
    Apps(Vec<App>),
    Icon(String, paint::Pixels),
    Tasks(Vec<Task>),
}
struct Runtime {
    desk: Desktop,
    d: Data,
    views: Vec<View>,
    mask: Arc<AtomicU32>,
    rx: Receiver<Update>,
    sample: Receiver<monitor::Values>,
    tray_rx: Receiver<Vec<shell::Tray>>,
    tray_tx: Sender<(String, bool)>,
    running: bool,
    pressed: Option<(usize, A)>,
    ticks: u32,
    shot: bool,
    started: Instant,
    hidden: bool,
}
impl Runtime {
    fn new(live: bool, shot: bool, root: PathBuf) -> windows::core::Result<Self> {
        unsafe {
            let hwnd = window("Fossil Dock", true);
            if hwnd.is_null() {
                return Err(windows::core::Error::from_thread());
            }
            let cfg = Config::load(root);
            let mut desk = Desktop::new(hwnd, live);
            let dpi = scale(hwnd);
            let (w, _) = screen();
            let u = unit(w as f32 / dpi, cfg.pins.len() + 4, cfg.percent);
            let height = reserve(u, dpi);
            desk.place(height, true);
            let mut views = vec![];
            for (h, page) in [
                (hwnd, Dock),
                (window("Fossil 启动器", false), Home),
                (window("Fossil 设置", false), General),
            ] {
                if h.is_null() {
                    return Err(windows::core::Error::from_thread());
                }
                views.push(View::new(h, page, (2, 2), dpi)?);
            }
            gesture::attach(views[1].hwnd);
            DragAcceptFiles(hwnd, 1);
            let (tx, rx) = mpsc::channel();
            let (request, req) = mpsc::channel::<String>();
            let tid = hwnd as usize;
            let a = tx.clone();
            std::thread::spawn(move || {
                init();
                if let Ok(list) = catalog() {
                    let _ = a.send(Update::Apps(list));
                    send(tid)
                }
            });
            let t = tx.clone();
            std::thread::spawn(move || {
                init();
                while let Ok(path) = req.recv() {
                    if let Some(p) = paint::icon(&path, 128) {
                        if t.send(Update::Icon(path, p)).is_err() {
                            break;
                        }
                        send(tid)
                    }
                }
            });
            std::thread::spawn(move || {
                init();
                loop {
                    if tx.send(Update::Tasks(tasks())).is_err() {
                        break;
                    }
                    send(tid);
                    std::thread::sleep(Duration::from_millis(650));
                }
            });
            let (tray_tx, tray_rx) = tray_worker();
            let mask = Arc::new(AtomicU32::new(cfg.mask));
            let sample = monitor::worker(
                mask.clone(),
                live && !std::env::args().any(|a| a == "--no-elevation"),
            );
            let d = Data {
                draft: cfg.home.clone(),
                cfg,
                apps: vec![],
                tasks: vec![],
                extra: vec![],
                icons: HashMap::new(),
                requested: HashSet::new(),
                request,
                front: 0,
                tray: vec![],
                values: std::array::from_fn(|_| "—".into()),
                volume: monitor::volume(),
                live,
                group: String::new(),
                online: true,
            };
            let mut rt = Self {
                desk,
                d,
                views,
                mask,
                rx,
                sample,
                tray_rx,
                tray_tx,
                running: true,
                pressed: None,
                ticks: 0,
                shot,
                started: Instant::now(),
                hidden: false,
            };
            rt.views[0].visible = true;
            rt.fit(true)?;
            rt.desk.keys(rt.d.cfg.win);
            SetTimer(hwnd, TICK, 1000, None);
            SetTimer(hwnd, SETTLE, 1650, None);
            Ok(rt)
        }
    }
    fn height(&self) -> i32 {
        let dpi = scale(self.desk.hwnd);
        reserve(
            unit(
                screen().0 as f32 / dpi,
                self.d.cfg.pins.len() + 4,
                self.d.cfg.percent,
            ),
            dpi,
        )
    }
    fn fit(&mut self, force: bool) -> windows::core::Result<()> {
        let dpi = scale(self.desk.hwnd);
        let height = self.height();
        self.desk.place(height, force);
        let w = screen().0;
        let area = work();
        let u = unit(
            w as f32 / dpi,
            self.d.cfg.pins.len() + 4,
            self.d.cfg.percent,
        );
        for v in &mut self.views {
            if !v.visible {
                continue;
            }
            let (width, height) = match v.page {
                Dock => (w, ((u * 1.5 + 25.) * dpi).ceil() as i32),
                page => {
                    let (x, y) = match page {
                        General | Pins | Tray => (752., 610.),
                        Center => (372., 300.),
                        Overflow => (460., 388.),
                        _ => (812., 762.),
                    };
                    let s = dpi
                        .min((area.right - area.left) as f32 / x)
                        .min((area.bottom - area.top) as f32 / y);
                    ((x * s) as i32, (y * s) as i32)
                }
            };
            let size = (width, height);
            let ratio = match v.page {
                Dock => dpi,
                General | Pins | Tray => width as f32 / 752.,
                Center => width as f32 / 372.,
                Overflow => width as f32 / 460.,
                _ => width as f32 / 812.,
            };
            if v.c.size != size || v.c.dpi != ratio {
                v.c = paint::Canvas::new(width, height, ratio)?;
                v.sizes.clear();
            }
            let mid = (area.left + area.right - width) / 2;
            let bottom = if self.d.live {
                area.bottom
            } else {
                self.desk.anchor - reserve(u, dpi)
            };
            v.origin = match v.page {
                Dock => (0, self.desk.anchor - height),
                General | Tray | Pins => (mid, (area.top + area.bottom - height) / 2),
                Center | Overflow => (area.right - width - 10, bottom - height - 8),
                _ => (mid, bottom - height - 6),
            };
            v.dirty = true;
        }
        Ok(())
    }
    fn refresh(&mut self) {
        for v in &mut self.views {
            v.dirty = true
        }
    }
    fn save(&mut self, key: &str) {
        if key == "txt" {
            self.d.sync_running();
        }
        if let Err(e) = self.d.cfg.save(key) {
            message(&format!("无法保存设置：{e}"))
        }
        self.refresh()
    }
    fn hide(&mut self, i: usize) {
        unsafe {
            let v = &mut self.views[i];
            v.visible = false;
            ShowWindow(v.hwnd, SW_HIDE);
            if let Ok(tiny) = paint::Canvas::new(2, 2, v.c.dpi) {
                v.c = tiny;
            }
        }
    }
    fn show(&mut self, page: Page) {
        let i = if matches!(page, General | Pins | Tray) {
            2
        } else {
            1
        };
        if i == 2 && !self.views[i].visible {
            self.d.draft = self.d.cfg.home.clone()
        }
        self.views[i].change(page);
        self.views[i].visible = true;
        if self.fit(false).is_err() {
            return;
        }
        let v = &mut self.views[i];
        v.mouse = (-1000., -1000.);
        if v.draw(&mut self.d).is_err() {
            return;
        }
        if !self.shot {
            unsafe {
                SetWindowPos(
                    v.hwnd,
                    if i == 1 { HWND_TOPMOST } else { HWND_TOP },
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW,
                );
                SetForegroundWindow(v.hwnd);
                SetFocus(v.hwnd);
            }
        }
    }
    fn toggle(&mut self, page: Page) {
        if self.views[1].visible
            && (self.views[1].page == page
                || (page == Home && matches!(self.views[1].page, Apps | Groups)))
        {
            self.hide(1)
        } else {
            self.show(page)
        }
    }
    fn sync(&mut self) {
        unsafe {
            if self.desk.locked || self.shot {
                return;
            }
            let h = self.desk.hwnd;
            let hide = covered(h);
            if hide != self.hidden
                || (!hide
                    && (IsWindowVisible(h) == 0
                        || GetWindowLongW(h, GWL_EXSTYLE) as u32 & WS_EX_TOPMOST == 0))
            {
                self.hidden = hide;
                if hide {
                    ShowWindow(h, SW_HIDE);
                } else {
                    SetWindowPos(
                        h,
                        HWND_TOPMOST,
                        0,
                        0,
                        0,
                        0,
                        SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOMOVE | SWP_SHOWWINDOW,
                    );
                    self.views[0].dirty = true;
                }
            }
        }
    }
    fn data(&mut self) {
        while let Ok(update) = self.rx.try_recv() {
            match update {
                Update::Apps(a) => {
                    for p in self
                        .d
                        .cfg
                        .home
                        .iter()
                        .chain(a.iter().take(70).map(|a| &a.path))
                    {
                        if self.d.requested.insert(p.clone()) {
                            let _ = self.d.request.send(p.clone());
                        }
                    }
                    self.d.apps = a;
                    self.d.sync_running();
                    self.refresh()
                }
                Update::Icon(p, b) => {
                    if self.d.cfg.pins.contains(&p)
                        || self.d.extra.contains(&p)
                        || p == BIN
                        || p == DOWNLOAD
                    {
                        self.views[0].dirty = true;
                    }
                    self.d.icons.insert(p, b);
                    self.views[1].dirty = true;
                    self.views[2].dirty = true;
                }
                Update::Tasks(t) => {
                    self.d.tasks = t;
                    self.d.sync_running();
                    self.views[0].dirty = true
                }
            }
        }
    }
    fn tick(&mut self) {
        self.ticks += 1;
        self.data();
        while let Ok(list) = self.tray_rx.try_recv() {
            self.d.tray = list;
            self.refresh()
        }
        while let Ok(v) = self.sample.try_recv() {
            self.d.values = v
        }
        if let Some(icon) = self
            .d
            .tray
            .iter()
            .find(|t| t.id.starts_with("trafficmonitor#"))
        {
            for line in icon.tooltip.lines() {
                let Some((k, v)) = line.split_once([':', '：']) else {
                    continue;
                };
                let key = k.to_lowercase().replace(' ', "");
                let i = match key.as_str() {
                    "cpu温度" | "cputemperature" | "cputemp" => 6,
                    "主板温度" | "motherboardtemperature" | "mainboardtemperature" => 4,
                    _ => continue,
                };
                if self.d.values[i] == "—" && v.contains(['°', '℃']) && !v.contains('F') {
                    if let Ok(t) = v
                        .trim()
                        .trim_end_matches(['°', '℃', 'C', ' '])
                        .parse::<f32>()
                    {
                        if (1.0..150.0).contains(&t) {
                            self.d.values[i] = format!("{t:.0}°C")
                        }
                    }
                }
            }
        }
        self.d.front = unsafe { GetForegroundWindow() } as usize;
        self.d.volume = monitor::volume();
        self.d.online = unsafe { InternetGetConnectedState(null_mut(), 0) } != 0;
        self.views[0].dirty = true;
        if self.views[1].page == Center {
            self.views[1].dirty = true
        }
        if self.ticks % 2 == 0 {
            let old = self.desk.anchor;
            self.desk.check(self.height());
            if old != self.desk.anchor {
                let _ = self.fit(false);
            }
            self.sync()
        }
    }
    fn pin(&mut self, p: String) {
        if self.d.cfg.pins.contains(&p) {
            self.d.cfg.pins.retain(|x| x != &p)
        } else if self.d.cfg.pins.len() < 19 {
            unique(&mut self.d.cfg.pins, p)
        } else {
            message("Dock 已满");
            return;
        }
        self.save("txt");
        let _ = self.fit(true);
    }
    fn context(&mut self, i: usize, action: A) {
        let h = self.views[i].hwnd;
        match action {
            A::Item(p) if self.d.extra.contains(&p) => {
                if menu(h, &["固定到 Dock".into()]) == Some(0) {
                    self.pin(p)
                }
            }
            A::Item(p) if self.d.cfg.pins.contains(&p) => {
                if menu(h, &[format!("取消固定 {}", self.d.name(&p))]) == Some(0) {
                    self.pin(p)
                }
            }
            A::Launch(p) if !p.starts_with("ms-settings:") => {
                let pin = if self.d.cfg.pins.contains(&p) {
                    "从 Dock 移除"
                } else {
                    "固定到 Dock"
                };
                let mut options = vec![pin.into(), "恢复自动分组".into(), "新建分组…".into()];
                let groups = self.d.groups();
                options.extend(groups.iter().map(|g| format!("移至  ·  {g}")));
                if let Some(k) = menu(h, &options) {
                    if k == 0 {
                        self.pin(p)
                    } else if k == 2 {
                        let v = &mut self.views[i];
                        v.group_target = Some(p);
                        v.query.clear();
                        v.dirty = true;
                    } else {
                        if k == 1 {
                            self.d.cfg.groups.remove(&p);
                        } else {
                            self.d.cfg.groups.insert(p, groups[k - 3].clone());
                        }
                        self.save("groups")
                    }
                }
            }
            A::TrayIcon(id) => {
                self.hide(1);
                let _ = self.tray_tx.send((id, true));
            }
            _ => {}
        }
    }
    fn act(&mut self, i: usize, a: A) {
        match a {
            A::Quit => self.running = false,
            A::Close => self.hide(i),
            A::Tab(p) => {
                if i == 0 && matches!(p, Center | Overflow) {
                    self.toggle(p)
                } else {
                    self.show(p)
                }
            }
            A::Item(p) => match p.as_str() {
                START => self.toggle(Home),
                SETTINGS => {
                    if self.views[2].visible {
                        unsafe {
                            SetForegroundWindow(self.views[2].hwnd);
                        }
                    } else {
                        self.show(General)
                    }
                }
                _ => {
                    let found = matches(&p, &self.d.apps, &self.d.tasks);
                    match found.len() {
                        0 => launch(&p),
                        1 => focus(found[0]),
                        _ => {
                            if let Some(j) = menu(
                                self.desk.hwnd,
                                &found.iter().map(|t| t.title.clone()).collect::<Vec<_>>(),
                            ) {
                                focus(found[j])
                            }
                        }
                    }
                }
            },
            A::Launch(p) => {
                self.hide(1);
                launch(&p)
            }
            A::Metric(j) => {
                self.d.cfg.mask ^= 1 << j;
                self.mask.store(self.d.cfg.mask, Ordering::Relaxed);
                self.save("metrics");
            }
            A::Scale(delta) => {
                self.d.cfg.percent = (self.d.cfg.percent + delta).clamp(60, 150);
                self.save("size");
                let _ = self.fit(true);
                if self.d.live {
                    realign(self.desk.hwnd)
                }
            }
            A::Win => {
                self.d.cfg.win = !self.d.cfg.win;
                self.desk.keys(self.d.cfg.win);
                self.save("win-off")
            }
            A::TrayIcon(id) => {
                self.hide(1);
                let _ = self.tray_tx.send((id, false));
            }
            A::Toggle(id) => {
                if !self.d.cfg.hidden.remove(&id) {
                    self.d.cfg.hidden.insert(id);
                }
                self.save("hidden-tray.txt")
            }
            A::All(on) => {
                if on {
                    self.d.cfg.hidden.clear()
                } else {
                    self.d
                        .cfg
                        .hidden
                        .extend(self.d.tray.iter().map(|t| t.id.clone()))
                }
                self.save("hidden-tray.txt")
            }
            A::Group(g) => {
                self.d.group = g;
                self.views[i].scroll = 0;
            }
            A::Pick(folder) => {
                if let Ok(path) = choose(folder) {
                    unique(&mut self.d.draft, path)
                }
            }
            A::Move(j, delta) => {
                let to = j as i32 + delta;
                if j < self.d.draft.len() && to >= 0 && (to as usize) < self.d.draft.len() {
                    if delta == 0 {
                        self.d.draft.remove(j);
                    } else {
                        self.d.draft.swap(j, to as usize)
                    }
                }
            }
            A::Add(p) => unique(&mut self.d.draft, p),
            A::Save => {
                self.d.cfg.home = self.d.draft.clone();
                self.save("home");
                self.hide(i)
            }
            A::Key(key) => {
                if key == 78 {
                    self.hide(1)
                }
                send_key(key)
            }
            A::Volume(v) => {
                monitor::set_volume(v);
                self.d.volume = monitor::volume()
            }
            A::Scroll(s) => self.views[i].scroll = (s.max(0) as usize).min(self.views[i].max),
            A::Clear => {
                self.views[i].query.clear();
                self.views[i].scroll = 0
            }
            A::Retry => {
                if self.d.live {
                    self.mask.store(0, Ordering::Relaxed);
                    unsafe {
                        SetTimer(self.desk.hwnd, 5, 2250, None);
                    }
                }
            }
            _ => {}
        }
        self.views[i].dirty = true;
    }
    fn event(&mut self, (h, m, w, l): Event) {
        unsafe {
            let Some(i) = self.views.iter().position(|v| v.hwnd == h) else {
                return;
            };
            let v = &mut self.views[i];
            let dpi = v.c.dpi;
            let x = l as i16 as f32 / dpi;
            let y = (l >> 16) as i16 as f32 / dpi;
            match m {
                WM_CLOSE => {
                    if i == 0 {
                        self.running = false
                    } else {
                        self.hide(i)
                    }
                }
                WM_ENDSESSION if w != 0 => self.running = false,
                WM_KILLFOCUS if i == 1 && GetForegroundWindow() != h => self.hide(i),
                WM_TIMER => match w {
                    TICK => self.tick(),
                    FRAME => v.dirty = true,
                    SETTLE => {
                        KillTimer(h, SETTLE);
                        let _ = self.fit(true);
                        self.sync();
                        if self.d.live {
                            realign(self.desk.hwnd)
                        }
                    }
                    5 => {
                        KillTimer(h, 5);
                        self.mask.store(self.d.cfg.mask, Ordering::Relaxed);
                    }
                    _ => {}
                },
                DATA => self.data(),
                WM_MOUSEMOVE => {
                    let mut track = TRACKMOUSEEVENT {
                        cbSize: size_of::<TRACKMOUSEEVENT>() as _,
                        dwFlags: TME_LEAVE,
                        hwndTrack: h,
                        dwHoverTime: 0,
                    };
                    TrackMouseEvent(&mut track);
                    v.mouse = (x, y);
                    v.dirty = true;
                }
                0x2a3 => {
                    v.mouse = (-1000., -1000.);
                    v.dirty = true
                }
                WM_LBUTTONDOWN => {
                    let a = v.at(x, y);
                    if a == A::Drag {
                        ReleaseCapture();
                        SendMessageW(h, WM_NCLBUTTONDOWN, HTCAPTION as _, 0);
                        let r = bounds(h);
                        v.origin = (r.left, r.top)
                    } else {
                        self.pressed = Some((i, a))
                    }
                }
                WM_LBUTTONUP => {
                    let a = v.at(x, y);
                    if let Some((target, pressed)) = self.pressed.take() {
                        if target == i && pressed == a {
                            self.act(i, a)
                        }
                    }
                }
                WM_RBUTTONUP => {
                    let action = v.at(x, y);
                    self.context(i, action)
                }
                REFIT if i == 1 && v.query.is_empty() && matches!(v.page, Home | Apps | Groups) => {
                    let ix = (v.page as i32 - 1 + w as i32 - 1).clamp(0, 2);
                    self.show([Home, Apps, Groups][ix as usize]);
                }
                WM_MOUSEWHEEL | WM_MOUSEHWHEEL => {
                    let delta = ((w >> 16) as i16).signum() as i32;
                    if i == 0 && down(17) {
                        self.act(0, A::Scale(10 * delta))
                    } else if i == 1
                        && m == WM_MOUSEHWHEEL
                        && matches!(v.page, Home | Apps | Groups)
                    {
                        let ix = (v.page as i32 - 1 + delta).clamp(0, 2);
                        self.show([Home, Apps, Groups][ix as usize]);
                    } else {
                        let scroll = v.scroll as i32 - delta;
                        self.act(i, A::Scroll(scroll))
                    }
                }
                WM_DROPFILES => {
                    let drop = w as *mut _;
                    let count = DragQueryFileW(drop, u32::MAX, null_mut(), 0);
                    for j in 0..count {
                        let mut s = [0; 32768];
                        let n = DragQueryFileW(drop, j, s.as_mut_ptr(), s.len() as _);
                        if n > 0 && self.d.cfg.pins.len() < 19 {
                            unique(
                                &mut self.d.cfg.pins,
                                String::from_utf16_lossy(&s[..n as usize]),
                            )
                        }
                    }
                    DragFinish(drop);
                    self.save("txt");
                    let _ = self.fit(true);
                }
                WM_KEYDOWN if i == 1 && v.group_target.is_some() && (w == 13 || w == 27) => {
                    let g = v.query.trim().to_owned();
                    if w == 13 && !g.is_empty() {
                        let p = v.group_target.take().unwrap();
                        self.d.cfg.groups.insert(p, g.clone());
                        self.d.group = g;
                        self.save("groups");
                        self.views[i].change(Page::Groups)
                    } else {
                        v.group_target = None;
                        v.query.clear();
                        v.dirty = true;
                    }
                }
                WM_KEYDOWN if i != 0 => match w {
                    27 => self.hide(i),
                    13 => {
                        let a = v.first.clone().unwrap_or(A::None);
                        self.act(i, a)
                    }
                    8 => {
                        v.query.pop();
                        v.scroll = 0;
                        v.dirty = true
                    }
                    _ => {}
                },
                WM_CHAR if matches!(v.page, Home | Apps | Groups | Pins) => {
                    if let Some(ch) = char::from_u32(w as u32).filter(|c| !c.is_control()) {
                        if v.query.len() < 240 {
                            v.query.push(ch);
                            v.scroll = 0;
                            v.dirty = true
                        }
                    }
                }
                WINKEY => self.toggle(if w == 0 { Home } else { Center }),
                WM_WTSSESSION_CHANGE if w == 7 => self.desk.locked = true,
                WM_WTSSESSION_CHANGE if w == 8 => {
                    self.desk.locked = false;
                    self.sync();
                    SetTimer(self.desk.hwnd, SETTLE, 1400, None);
                }
                APPBAR if w == 2 => self.sync(),
                APPBAR if w == 1 => {
                    let _ = self.fit(false);
                }
                WM_DISPLAYCHANGE | WM_DPICHANGED | WM_POWERBROADCAST => {
                    SetTimer(self.desk.hwnd, SETTLE, 500, None);
                }
                _ if m == self.desk.restart => {
                    self.desk.reset();
                    SetTimer(self.desk.hwnd, SETTLE, 1000, None);
                }
                _ => {}
            }
        }
    }
    fn render(&mut self) -> windows::core::Result<()> {
        unsafe {
            for v in &mut self.views {
                if !v.visible || !v.dirty {
                    continue;
                }
                v.draw(&mut self.d)?;
                if v.page == Dock {
                    if v.moving {
                        SetTimer(v.hwnd, FRAME, 10, None);
                    } else {
                        KillTimer(v.hwnd, FRAME);
                    }
                }
            }
            Ok(())
        }
    }
    fn run(&mut self) -> windows::core::Result<()> {
        unsafe {
            self.render()?;
            if !self.shot {
                self.sync();
            }
            let mut msg = MSG::default();
            while self.running {
                if GetMessageW(&mut msg, null_mut(), 0, 0) <= 0 {
                    break;
                }
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
                while let Some(e) = EVENTS.with_borrow_mut(|q| q.pop_front()) {
                    self.event(e)
                }
                self.render()?;
                if self.shot && self.started.elapsed() > Duration::from_secs(4) {
                    let mut times = vec![];
                    for j in 0..90 {
                        let v = &mut self.views[0];
                        v.mouse.0 = v.dims().0 / 2. - 200. + j as f32 * 5.;
                        v.last = Instant::now() - Duration::from_millis(16);
                        let t = Instant::now();
                        v.draw(&mut self.d)?;
                        times.push(t.elapsed().as_micros());
                    }
                    times.sort();
                    let _ = fs::write(
                        "frames.txt",
                        format!(
                            "render_us p50={} p95={} max={}",
                            times[45], times[85], times[89]
                        ),
                    );
                    self.views[0].sizes.clear();
                    self.views[0].mouse.0 = -1000.;
                    self.views[0].draw(&mut self.d)?;
                    self.views[0].c.snapshot("dock.bgra");
                    for (page, name, i) in [
                        (Apps, "apps", 1),
                        (General, "settings", 2),
                        (Pins, "pins", 2),
                        (Tray, "tray", 2),
                        (Center, "center", 1),
                    ] {
                        self.show(page);
                        self.views[i].c.snapshot(&format!("{name}.bgra"));
                    }
                    break;
                }
            }
            Ok(())
        }
    }
}
fn main() {
    unsafe {
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let args: Vec<_> = std::env::args().collect();
        if args.get(1).map(String::as_str) == Some("--guard") {
            if let Some(id) = args.get(2).and_then(|a| a.parse().ok()) {
                guard(id)
            }
            return;
        }
        let live = args.iter().any(|a| a == "--live");
        let shot = !live && args.iter().any(|a| a == "--snapshot");
        let Some(_mutex) = singleton(live) else {
            message("Dock 已运行，请先退出当前版本。");
            return;
        };
        init();
        let root: PathBuf = if live && !args.iter().any(|a| a == "--sandbox") {
            local()
        } else {
            let dst = local().join("FossilRustPreview");
            if fs::create_dir_all(&dst).is_err() {
                return;
            }
            for key in [
                "txt",
                "size",
                "metrics",
                "home",
                "groups",
                "hidden-tray.txt",
                "win-off",
            ] {
                let dest = file(&dst, key);
                if !dest.exists() && file(&local(), key).is_file() {
                    let _ = fs::copy(file(&local(), key), dest);
                }
            }
            dst
        };
        let cls = wide("FossilRustDock");
        let wc = WNDCLASSW {
            lpfnWndProc: Some(proc),
            hInstance: GetModuleHandleW(null()),
            lpszClassName: cls.as_ptr(),
            hCursor: LoadCursorW(null_mut(), IDC_ARROW),
            ..Default::default()
        };
        RegisterClassW(&wc);
        if let Err(e) = Runtime::new(live, shot, root).and_then(|mut rt| rt.run()) {
            if shot {
                let _ = fs::write("error.txt", e.to_string());
            } else {
                message(&format!("Dock 启动或绘制失败：{e}"))
            }
        }
    }
}
