use crate::{model::*, shell::*};
use std::{
    cell::Cell,
    os::windows::process::CommandExt,
    process::{Child, Command, Stdio},
    ptr::{null, null_mut},
};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::{Dwm::*, Gdi::*},
    System::{LibraryLoader::*, RemoteDesktop::*, Threading::*},
    UI::{HiDpi::*, Input::KeyboardAndMouse::*, Shell::*, WindowsAndMessaging::*},
};
pub const APPBAR: u32 = WM_APP + 22;
pub const WINKEY: u32 = WM_APP + 23;
pub const REFIT: u32 = WM_APP + 24;
pub const SYNC: u32 = WM_APP + 25;
pub fn work() -> RECT {
    unsafe {
        let mut r = RECT::default();
        SystemParametersInfoW(SPI_GETWORKAREA, 0, (&mut r as *mut RECT).cast(), 0);
        r
    }
}
pub fn scale(h: HWND) -> f32 {
    unsafe { GetDpiForWindow(h).max(96) as f32 / 96. }
}
pub fn screen() -> (i32, i32) {
    unsafe { (GetSystemMetrics(0), GetSystemMetrics(1)) }
}
pub fn bounds(h: HWND) -> RECT {
    unsafe {
        let mut r = RECT::default();
        GetWindowRect(h, &mut r);
        r
    }
}
fn frame(h: HWND) -> RECT {
    unsafe {
        let mut r = bounds(h);
        DwmGetWindowAttribute(
            h,
            DWMWA_EXTENDED_FRAME_BOUNDS as _,
            (&mut r as *mut RECT).cast(),
            size_of::<RECT>() as _,
        );
        r
    }
}
pub fn covered(bar: HWND) -> bool {
    unsafe {
        let h = GetForegroundWindow();
        if h.is_null()
            || h == bar
            || IsWindowVisible(h) == 0
            || IsIconic(h) != 0
            || MonitorFromWindow(h, 0) != MonitorFromWindow(bar, 0)
        {
            return false;
        }
        let mut name = [0; 128];
        let n = GetClassNameW(h, name.as_mut_ptr(), 128);
        if matches!(
            String::from_utf16_lossy(&name[..n as usize]).as_str(),
            "WorkerW" | "Progman" | "Shell_TrayWnd"
        ) {
            return false;
        }
        let r = frame(h);
        let (w, h) = screen();
        r.left <= 0 && r.top <= 0 && r.right >= w && r.bottom >= h
    }
}
pub fn realign(bar: HWND) {
    unsafe {
        let area = work();
        let mon = MonitorFromWindow(bar, 0);
        for t in tasks() {
            let h = t.h as HWND;
            if IsZoomed(h) == 0 || IsIconic(h) != 0 || MonitorFromWindow(h, 0) != mon {
                continue;
            }
            let r = frame(h);
            if r.bottom >= screen().1 && r.top <= 0 {
                continue;
            }
            let rect = bounds(h);
            let border = ((rect.right - rect.left - area.right + area.left) / 2).max(0);
            if rect.top != area.top - border || rect.bottom != area.bottom + border {
                SetWindowPos(
                    h,
                    null_mut(),
                    rect.left,
                    area.top - border,
                    rect.right - rect.left,
                    area.bottom - area.top + 2 * border,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS,
                );
            }
        }
    }
}
fn explorer() -> HWND {
    unsafe { FindWindowW(wide("Shell_TrayWnd").as_ptr(), null()) }
}
fn set_top(from: i32, to: i32) {
    unsafe {
        let mut r = work();
        if r.top == from && to != from && r.bottom > to {
            r.top = to;
            SystemParametersInfoW(
                SPI_SETWORKAREA,
                0,
                (&r as *const RECT).cast_mut().cast(),
                if to == 0 { 0 } else { 2 },
            );
        }
    }
}
pub fn restore(h: HWND) {
    unsafe {
        if h.is_null() || h != explorer() {
            return;
        }
        if IsWindowVisible(h) == 0 {
            ShowWindow(h, SW_SHOWNA);
        }
        let r = bounds(h);
        if r.top == 0 && r.right - r.left > r.bottom {
            set_top(0, r.bottom);
        }
    }
}
pub fn guard(id: usize) {
    use std::io::Read;
    let mut b = [0u8];
    if std::io::stdin().read_exact(&mut b).is_err() {
        restore(id as HWND)
    }
}
pub struct Desktop {
    pub live: bool,
    pub hwnd: HWND,
    pub anchor: i32,
    pub registered: bool,
    pub locked: bool,
    tray: HWND,
    guard: Option<Child>,
    hook: HHOOK,
    last: Option<(i32, i32, i32)>,
    pub restart: u32,
}
impl Desktop {
    pub fn new(hwnd: HWND, live: bool) -> Self {
        unsafe {
            if live {
                WTSRegisterSessionNotification(hwnd, 0);
            }
            Self {
                live,
                hwnd,
                anchor: work().bottom,
                registered: false,
                locked: false,
                tray: null_mut(),
                guard: None,
                hook: null_mut(),
                last: None,
                restart: RegisterWindowMessageW(wide("TaskbarCreated").as_ptr()),
            }
        }
    }
    fn data(&self) -> APPBARDATA {
        APPBARDATA {
            cbSize: size_of::<APPBARDATA>() as _,
            hWnd: self.hwnd,
            uCallbackMessage: APPBAR,
            uEdge: ABE_BOTTOM,
            ..Default::default()
        }
    }
    fn release(&mut self) {
        use std::io::Write;
        restore(self.tray);
        self.tray = null_mut();
        if let Some(mut child) = self.guard.take() {
            if let Some(mut input) = child.stdin.take() {
                let _ = input.write_all(&[1]);
            }
            let _ = child.wait();
        }
    }
    fn claim(&mut self) {
        unsafe {
            let h = explorer();
            let lost = self
                .guard
                .as_mut()
                .is_some_and(|g| matches!(g.try_wait(), Ok(Some(_))));
            if h != self.tray || lost {
                self.release();
            }
            if h.is_null() {
                return;
            }
            let b = bounds(h);
            let area = work();
            if self.tray.is_null() {
                if IsWindowVisible(h) == 0
                    || b.right - b.left <= b.bottom - b.top
                    || !((b.top == 0 && area.top == b.bottom)
                        || (b.bottom == screen().1 && b.top >= area.bottom))
                {
                    return;
                }
                let Ok(exe) = std::env::current_exe() else {
                    return;
                };
                let Ok(child) = Command::new(exe)
                    .args(["--guard", &(h as usize).to_string()])
                    .creation_flags(0x08000000)
                    .stdin(Stdio::piped())
                    .spawn()
                else {
                    return;
                };
                self.guard = Some(child);
                self.tray = h;
            }
            if IsWindowVisible(h) != 0 {
                ShowWindow(h, SW_HIDE);
            }
            if b.top == 0 && b.right - b.left > b.bottom {
                set_top(b.bottom, 0)
            }
        }
    }
    pub fn reset(&mut self) {
        self.registered = false;
        self.last = None;
    }
    pub fn place(&mut self, height: i32, force: bool) {
        unsafe {
            if !self.live {
                self.anchor = work().bottom;
                return;
            }
            let mut d = self.data();
            if !self.registered {
                self.registered = SHAppBarMessage(ABM_NEW, &mut d) != 0;
                self.last = None;
            }
            if !self.registered {
                self.anchor = work().bottom;
                return;
            }
            self.claim();
            let (w, h) = screen();
            d.rc = RECT {
                top: h - height,
                bottom: h,
                left: 0,
                right: w,
            };
            SHAppBarMessage(ABM_QUERYPOS, &mut d);
            let b = bounds(self.tray);
            let native =
                (!self.tray.is_null() && b.bottom == h && b.right - b.left > b.bottom - b.top)
                    .then_some(b.top);
            let (top, anchor) = allocation(height, h, d.rc.bottom, native);
            d.rc.top = top;
            let key = (top, d.rc.bottom, w);
            if force || self.last != Some(key) {
                SHAppBarMessage(ABM_SETPOS, &mut d);
                self.last = Some(key);
            }
            self.anchor = anchor;
        }
    }
    pub fn check(&mut self, height: i32) {
        if !self.live || self.locked {
            return;
        }
        let before = work();
        self.place(height, false);
        let after = work();
        if before.top != after.top || before.bottom != after.bottom {
            realign(self.hwnd)
        }
    }
    pub fn keys(&mut self, enable: bool) {
        unsafe {
            if !self.live {
                return;
            }
            if !enable && !self.hook.is_null() {
                UnhookWindowsHookEx(self.hook);
                self.hook = null_mut();
                KEY.set(Key::default());
            }
            if enable && self.hook.is_null() {
                BAR.set(self.hwnd);
                self.hook =
                    SetWindowsHookExW(WH_KEYBOARD_LL, Some(keyproc), GetModuleHandleW(null()), 0);
                if self.hook.is_null() {
                    message("Win 键注册失败，仍可点击启动器")
                }
            }
        }
    }
}
impl Drop for Desktop {
    fn drop(&mut self) {
        unsafe {
            if !self.live {
                return;
            }
            self.keys(false);
            WTSUnRegisterSessionNotification(self.hwnd);
            if self.registered {
                SHAppBarMessage(ABM_REMOVE, &mut self.data());
            }
            self.release();
        }
    }
}
#[derive(Default, Clone, Copy)]
struct Key {
    held: u32,
    combo: bool,
    center: bool,
    swallow: bool,
}
thread_local! {static BAR:Cell<HWND>=const{Cell::new(null_mut())};static KEY:Cell<Key>=Cell::new(Key::default());}
pub fn down(v: i32) -> bool {
    unsafe { GetAsyncKeyState(v) < 0 }
}
unsafe extern "system" fn keyproc(code: i32, w: WPARAM, l: LPARAM) -> LRESULT {
    unsafe {
        if code >= 0 {
            let event = &*(l as *const KBDLLHOOKSTRUCT);
            if event.flags & LLKHF_INJECTED == 0 {
                let mut k = KEY.get();
                let v = event.vkCode;
                let pressed = event.flags & LLKHF_UP == 0;
                if v == 65 && (k.swallow || (pressed && k.held != 0 && !k.combo)) {
                    if !k.swallow {
                        PostMessageW(BAR.get(), WINKEY, 1, 0);
                    }
                    k.swallow = pressed;
                    k.center = true;
                    k.combo = true;
                    KEY.set(k);
                    return 1;
                }
                if v == 91 || v == 92 {
                    if pressed && k.held == 0 {
                        k.held = v;
                        k.combo = down(16) || down(17) || down(18);
                        k.center = false;
                    } else if v != k.held {
                        k.combo = true
                    } else if !pressed {
                        k.held = 0;
                        if (!k.combo || k.center) && !down(17) {
                            // Release Win inside Ctrl so Explorer never receives a bare Win-up.
                            let input = |vk, scan, flags| INPUT {
                                r#type: INPUT_KEYBOARD,
                                Anonymous: INPUT_0 {
                                    ki: KEYBDINPUT {
                                        wVk: vk,
                                        wScan: scan,
                                        dwFlags: flags,
                                        ..Default::default()
                                    },
                                },
                            };
                            let inputs = [
                                input(0xa2, 0x1d, 0),
                                input(v as u16, v as u16, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP),
                                input(0xa2, 0x1d, KEYEVENTF_KEYUP),
                            ];
                            let sent = SendInput(3, inputs.as_ptr(), size_of::<INPUT>() as i32);
                            if sent > 0 && sent < 3 {
                                keybd_event(0xa2, 0x1d, KEYEVENTF_KEYUP, 0);
                            }
                            if sent >= 2 {
                                KEY.set(k);
                                if !k.combo {
                                    PostMessageW(BAR.get(), WINKEY, 0, 0);
                                }
                                return 1;
                            }
                        }
                    }
                } else if pressed && k.held != 0 {
                    k.combo = true;
                    k.center = false;
                }
                KEY.set(k);
            }
        }
        CallNextHookEx(null_mut(), code, w, l)
    }
}
pub fn singleton(live: bool) -> Option<HANDLE> {
    unsafe {
        let name = wide(if live {
            "GrantDock0"
        } else {
            "FossilDockPreview"
        });
        let h = CreateMutexW(null(), 0, name.as_ptr());
        if h.is_null() || GetLastError() == ERROR_ALREADY_EXISTS {
            if !h.is_null() {
                CloseHandle(h);
            }
            None
        } else {
            Some(h)
        }
    }
}
