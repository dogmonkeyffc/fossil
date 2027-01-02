//! Read two-finger horizontal gestures when the OS exports precision touchpad APIs.
//! The registered window still dispatches vertical scroll and legacy mouse events.
use std::cell::Cell;
use windows_sys::Win32::{
    Foundation::{HWND, POINT, RECT},
    System::LibraryLoader::{GetModuleHandleW, GetProcAddress},
};
#[derive(Clone, Copy, Default)]
#[repr(C)]
struct Contact {
    kind: u32,
    id: u32,
    frame: u32,
    flags: u32,
    device: usize,
    window: usize,
    pixel: POINT,
    metric: POINT,
    raw: POINT,
    raw_metric: POINT,
    time: u32,
    history: u32,
    input: i32,
    keys: u32,
    counter: u64,
    button: u32,
    touch_flags: u32,
    mask: u32,
    rect: RECT,
    raw_rect: RECT,
    orientation: u32,
    pressure: u32,
}
type Read = unsafe extern "system" fn(u32, *mut u32, *mut Contact) -> i32;
type Register = unsafe extern "system" fn(HWND, i32) -> i32;
#[derive(Default, Copy, Clone)]
struct Gesture {
    start: Option<(i32, i32)>,
    dx: i32,
    dy: i32,
}
impl Gesture {
    fn feed(&mut self, point: Option<(i32, i32)>) -> i32 {
        if let Some((x, y)) = point {
            let (a, b) = *self.start.get_or_insert((x, y));
            self.dx = x - a;
            self.dy = y - b;
            return 0;
        }
        let g = std::mem::take(self);
        if g.dx.abs() >= 1000 && g.dx.abs() as f32 > g.dy.abs() as f32 * 1.2 {
            -g.dx.signum()
        } else {
            0
        }
    }
}
thread_local! {
static INPUT:Cell<Option<(HWND,Read,Gesture)>>=const{Cell::new(None)};
}
pub fn attach(h: HWND) {
    unsafe {
        let u = GetModuleHandleW(windows_sys::core::w!("user32.dll"));
        if let (Some(reg), Some(read)) = (
            GetProcAddress(u, c"RegisterTouchpadCapableWindow".as_ptr().cast()),
            GetProcAddress(u, c"GetPointerFrameTouchpadInfo".as_ptr().cast()),
        ) {
            let f = std::mem::transmute::<unsafe extern "system" fn() -> isize, Register>(reg);
            if f(h, 1) != 0 {
                INPUT.set(Some((
                    h,
                    std::mem::transmute::<unsafe extern "system" fn() -> isize, Read>(read),
                    Gesture::default(),
                )))
            }
        }
    }
}
pub fn input(h: HWND, id: u32, up: bool) -> i32 {
    let Some((target, read, mut gesture)) = INPUT.get() else {
        return 0;
    };
    if h != target {
        return 0;
    }
    let mut contacts = [Contact::default(); 5];
    let mut count = 5;
    if unsafe { read(id, &mut count, contacts.as_mut_ptr()) } == 0 || count == 0 {
        return 0;
    }
    let a = contacts[0];
    let b = contacts[1];
    let step = if count > 2 || (a.flags | b.flags) & 0x8000 != 0 {
        gesture = Gesture::default();
        0
    } else if !up && count == 2 && a.flags & b.flags & 4 != 0 {
        gesture.feed(Some((
            (a.metric.x + b.metric.x) / 2,
            (a.metric.y + b.metric.y) / 2,
        )))
    } else {
        gesture.feed(None)
    };
    INPUT.set(Some((target, read, gesture)));
    step
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn swipe() {
        let mut g = Gesture::default();
        g.feed(Some((3000, 0)));
        g.feed(Some((1500, 100)));
        assert_eq!(g.feed(None), 1);
        assert_eq!(g.feed(None), 0);
        g.feed(Some((3000, 0)));
        g.feed(Some((1750, 1800)));
        assert_eq!(g.feed(None), 0)
    }
}
