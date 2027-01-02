use crate::{model::*, monitor, paint::*, shell::*};
use std::{
    collections::{HashMap, HashSet},
    sync::mpsc::Sender,
    time::Instant,
};
use windows_sys::Win32::{Foundation::HWND, System::SystemInformation::GetLocalTime};
#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Page {
    Dock,
    Home,
    Apps,
    Groups,
    General,
    Pins,
    Tray,
    Overflow,
    Center,
}
use Page::*;
#[derive(Clone, PartialEq, Debug)]
pub enum Action {
    None,
    Close,
    Quit,
    Tab(Page),
    Launch(String),
    Item(String),
    Move(usize, i32),
    Add(String),
    Pick(bool),
    Metric(usize),
    Scale(i32),
    Win,
    TrayIcon(String),
    Toggle(String),
    All(bool),
    Group(String),
    Key(u8),
    Volume(i32),
    Save,
    Scroll(i32),
    Clear,
    Retry,
    Drag,
}
pub struct Data {
    pub cfg: Config,
    pub apps: Vec<App>,
    pub icons: HashMap<String, Pixels>,
    pub requested: HashSet<String>,
    pub request: Sender<String>,
    pub tasks: Vec<Task>,
    pub extra: Vec<String>,
    pub front: usize,
    pub tray: Vec<crate::shell::Tray>,
    pub values: monitor::Values,
    pub volume: (i32, bool),
    pub live: bool,
    pub draft: Vec<String>,
    pub group: String,
    pub online: bool,
}
impl Data {
    pub fn sync_running(&mut self) {
        crate::shell::sync_running(&mut self.extra, &self.cfg.pins, &self.apps, &self.tasks);
    }
    pub fn name(&self, p: &str) -> String {
        self.apps
            .iter()
            .find(|a| a.path == p)
            .map(|a| a.name.clone())
            .unwrap_or_else(|| label(p))
    }
    pub fn group<'a>(&'a self, a: &'a App) -> &'a str {
        self.cfg.groups.get(&a.path).unwrap_or(&a.group)
    }
    pub fn groups(&self) -> Vec<String> {
        let mut g: Vec<String> = GROUPS.iter().map(|x| x.0.into()).collect();
        for name in self.cfg.groups.values() {
            unique(&mut g, name.clone());
        }
        g
    }
    pub fn search(&self, q: &str, group: bool) -> Vec<String> {
        let mut v: Vec<_> = self
            .apps
            .iter()
            .filter(|a| !group || self.group.is_empty() || self.group(a) == self.group)
            .map(|a| (a.rank(q), a))
            .filter(|a| a.0 < 99)
            .collect();
        v.sort_by_key(|a| a.0);
        v.into_iter().map(|(_, a)| a.path.clone()).collect()
    }
    pub fn draw_icon(&mut self, c: &mut Canvas, r: R, key: &str) {
        if key == START {
            let g = r.2 * 0.055;
            let s = (r.2 - g) * 0.5;
            for i in 0..4 {
                c.round(
                    R(
                        r.0 + (i % 2) as f32 * (s + g),
                        r.1 + (i / 2) as f32 * (s + g),
                        s,
                        s,
                    ),
                    s * 0.24,
                    [0xff55cbff, 0xff49baff, 0xff3daaff, 0xff2384fa][i],
                );
            }
            return;
        }
        if key == SETTINGS {
            c.symbol(r, "\u{e713}", r.2 * 0.93, WHITE);
            return;
        }
        if !c.image(r, key, self.icons.get(key)) {
            if self.requested.insert(key.into()) {
                let _ = self.request.send(key.into());
            }
            c.round(r, r.2 * 0.25, 0xff405578);
            c.text(
                r,
                &self.name(key).chars().take(1).collect::<String>(),
                r.2 * 0.46,
                WHITE,
            )
        }
    }
}
pub struct View {
    pub hwnd: HWND,
    pub c: Canvas,
    pub page: Page,
    pub visible: bool,
    pub mouse: (f32, f32),
    pub hits: Vec<(R, Action)>,
    pub query: String,
    pub scroll: usize,
    pub max: usize,
    pub first: Option<Action>,
    pub sizes: Vec<f32>,
    pub last: Instant,
    pub dirty: bool,
    pub moving: bool,
    pub origin: (i32, i32),
    pub group_target: Option<String>,
}
impl View {
    pub fn new(hwnd: HWND, page: Page, size: (i32, i32), dpi: f32) -> windows::core::Result<Self> {
        Ok(Self {
            hwnd,
            c: Canvas::new(size.0, size.1, dpi)?,
            page,
            visible: false,
            mouse: (-1000., -1000.),
            hits: vec![],
            query: String::new(),
            scroll: 0,
            max: 0,
            first: None,
            sizes: vec![],
            last: Instant::now(),
            dirty: true,
            moving: false,
            origin: (0, 0),
            group_target: None,
        })
    }
    pub fn dims(&self) -> (f32, f32) {
        (
            self.c.size.0 as f32 / self.c.dpi,
            self.c.size.1 as f32 / self.c.dpi,
        )
    }
    pub fn at(&self, x: f32, y: f32) -> Action {
        self.hits
            .iter()
            .rev()
            .find(|(r, _)| r.hit(x, y))
            .map(|(_, a)| a.clone())
            .unwrap_or(Action::None)
    }
    pub fn button(&mut self, r: R, s: &str, a: Action, active: bool) {
        let hover = r.hit(self.mouse.0, self.mouse.1);
        self.c.round(
            r,
            8.,
            if active {
                0xff395779
            } else if hover {
                0xff495362
            } else {
                CARD
            },
        );
        self.c
            .text(r, s, 13., if active { 0xffc5e6ff } else { WHITE });
        self.hits.push((r, a))
    }
    pub fn hit(&mut self, r: R, a: Action) {
        if r.hit(self.mouse.0, self.mouse.1) {
            self.c.round(r, 8., HOVER)
        }
        self.hits.push((r, a))
    }
    pub fn change(&mut self, page: Page) {
        self.page = page;
        self.group_target = None;
        self.query.clear();
        self.scroll = 0;
        self.dirty = true
    }
    pub fn draw(&mut self, d: &mut Data) -> windows::core::Result<()> {
        self.hits.clear();
        self.first = None;
        self.c.start();
        if self.page == Dock {
            self.bar(d)
        } else {
            self.panel(d)
        }
        self.c.finish(self.hwnd, self.origin.0, self.origin.1)?;
        self.dirty = false;
        Ok(())
    }
    fn bar(&mut self, d: &mut Data) {
        let (w, h) = self.dims();
        let mut items = d.cfg.items();
        let at = items.len() - 3;
        items.splice(at..at, d.extra.iter().cloned());
        let n = items.len();
        let unit = unit(w, n, d.cfg.percent);
        let bar_h = unit * 1.1;
        let mid = h - 8. - bar_h.max(42.) / 2.;
        let dt = self.last.elapsed().as_secs_f32().clamp(0.001, 0.1);
        self.last = Instant::now();
        let mouse = self.mouse.0;
        let blend = 1. - (-dt / if mouse < 0. { 0.052 } else { 0.028 }).exp();
        if self.sizes.len() != n {
            self.sizes = vec![unit * 0.8; n]
        }
        self.moving = false;
        for (i, size) in self.sizes.iter_mut().enumerate() {
            let dx = (mouse - w / 2.) / unit + (n - 1) as f32 * 0.5
                - i as f32
                - if i >= n - 3 { 0.15 } else { -0.15 };
            let goal = unit * (0.8 + 0.23 * (-dx * dx * 0.85).exp());
            *size += (goal - *size) * blend;
            if (goal - *size).abs() < 0.04 {
                *size = goal
            } else {
                self.moving = true
            }
        }
        let width = self.sizes.iter().sum::<f32>() + (n as f32 * 0.2 + 0.6) * unit;
        let mut x = (w - width) / 2.;
        let top = mid - bar_h / 2.;
        self.c.glass(R(x, top, width, bar_h), bar_h / 2.);
        let room = ((w - (n as f32 + 1.4) * unit) / 2. - 22.).max(1.);
        x += unit * 0.15;
        let dpi = self.c.dpi;
        let aligned = |x: f32| (x * dpi).round() / dpi;
        for (i, p) in items.iter().enumerate() {
            if i == n - 3 {
                self.c.round(
                    R(x + unit * 0.15, mid - unit * 0.26, 1. / dpi, unit * 0.52),
                    0.,
                    0x65ffffff,
                );
                x += unit * 0.3
            }
            let sz = self.sizes[i];
            let cx = x + unit * 0.1 + sz / 2.;
            let r = R(x, mid + unit * 0.4 - sz, sz + unit * 0.2, sz + unit * 0.1);
            self.hits.push((r, Action::Item(p.clone())));
            let side = aligned(
                sz * if p == SETTINGS || p == START {
                    0.78
                } else {
                    0.91
                },
            );
            d.draw_icon(
                &mut self.c,
                R(
                    aligned(cx - side / 2.),
                    aligned(mid + unit * 0.4 - sz + (sz - side) / 2.),
                    side,
                    side,
                ),
                p,
            );
            let running = matches(p, &d.apps, &d.tasks);
            if !running.is_empty() {
                let front = running.iter().any(|t| t.h == d.front);
                let len = if front { 14. } else { 3. };
                self.c.round(
                    R(cx - len / 2., top + bar_h - 5., len, 3.),
                    1.5,
                    if front { BLUE } else { WHITE },
                );
            }
            x += sz + unit * 0.2;
        }
        self.pills(d, w, mid, room);
        let hint = match self.at(self.mouse.0, self.mouse.1) {
            Action::Item(p) => Some(d.name(&p)),
            Action::TrayIcon(id) => d.tray.iter().find(|t| t.id == id).map(|t| t.name.clone()),
            Action::Tab(Center) => Some("控制中心".into()),
            Action::Tab(Overflow) => Some("收起的图标".into()),
            Action::Key(78) => Some("通知和日历".into()),
            _ => None,
        };
        if let Some(s) = hint {
            let len = (s
                .chars()
                .map(|c| if c.is_ascii() { 7. } else { 13. })
                .sum::<f32>()
                + 26.)
                .clamp(52., w.min(310.));
            let r = R((self.mouse.0 - len / 2.).clamp(0., w - len), 1., len, 23.);
            self.c.round(r, 9., 0xf52d3542);
            self.c.text(r, &s, 11.5, WHITE);
        }
    }
    fn pills(&mut self, d: &mut Data, w: f32, mid: f32, room: f32) {
        let mut parts = vec![];
        let mut total = 24.;
        for (title, indices) in METRICS {
            let visible: Vec<_> = indices
                .iter()
                .copied()
                .filter(|i| d.cfg.mask & (1 << i) != 0)
                .collect();
            if visible.is_empty() {
                continue;
            }
            if !parts.is_empty() {
                parts.push(("", 16., 0));
                total += 16.
            }
            let len = if title == "运行时间" { 54. } else { 30. };
            parts.push((title, len, MUTED));
            total += len;
            for i in visible {
                let temp = [2, 4, 5, 6].contains(&i);
                let len = if i == 11 {
                    64.
                } else if i == 8 || i == 9 {
                    53.
                } else if temp {
                    41.
                } else {
                    37.
                };
                total += len;
                parts.push((d.values[i].as_str(), len, if temp { BLUE } else { WHITE }));
            }
        }
        let y = mid - 21.;
        if !parts.is_empty() {
            let k = (room / total).min(1.);
            let r = R(12., y, total * k, 42.);
            self.c.glass(r, 21.);
            self.hits.push((r, Action::Tab(General)));
            let mut x = 12. + 12. * k;
            for (s, len, color) in parts {
                let width = len * k;
                if s.is_empty() {
                    self.c
                        .round(R(x + width / 2., mid - 8., 0.7, 16.), 0., 0x55ffffff)
                } else {
                    self.c.text(R(x, y, width, 42.), s, 13. * k, color)
                }
                x += width;
            }
        }
        let shown: Vec<_> = d
            .tray
            .iter()
            .filter(|a| !d.cfg.hidden.contains(&a.id))
            .collect();
        let more = shown.len() < d.tray.len();
        let rows = if shown.len() > 1 && shown.len() as f32 * 30. + 190. > room {
            2
        } else {
            1
        };
        let cols = shown.len().div_ceil(rows);
        let len = 176. + if more { 23. } else { 0. } + cols as f32 * 30.;
        let k = (room / len).min(1.);
        let mut x = w - 12. - len * k;
        self.c.glass(R(x, y, len * k, 42.), 21.);
        x += 12. * k;
        if more {
            let r = R(x, y + 4., 23. * k, 34.);
            self.hit(r, Action::Tab(Overflow));
            self.c.symbol(r, "\u{e70e}", 13. * k, WHITE);
            x += 23. * k;
        }
        for (i, t) in shown.iter().enumerate() {
            let dy = if rows == 1 {
                0.
            } else {
                (i / cols) as f32 * 18. - 9.
            };
            let r = R(
                x + (i % cols) as f32 * 30. * k,
                mid + dy - 10.,
                30. * k,
                20.,
            );
            self.hit(r, Action::TrayIcon(t.id.clone()));
            let edge = if rows == 1 { 18. } else { 16. } * k;
            if !self.c.image(
                R(r.0 + (r.2 - edge) / 2., mid + dy - edge / 2., edge, edge),
                &format!("tray:{}", t.id),
                t.icon.as_ref(),
            ) {
                self.c.text(
                    r,
                    &t.name.chars().take(1).collect::<String>(),
                    11. * k,
                    WHITE,
                );
            }
        }
        x += cols as f32 * 30. * k;
        let r = R(x, y + 4., 54. * k, 34.);
        self.hit(r, Action::Tab(Center));
        self.c.symbol(
            R(x, y, 27. * k, 42.),
            if d.online { "\u{e839}" } else { "\u{e774}" },
            15. * k,
            WHITE,
        );
        self.c.symbol(
            R(x + 27. * k, y, 27. * k, 42.),
            if d.volume.1 { "\u{e74f}" } else { "\u{e995}" },
            15. * k,
            WHITE,
        );
        x += 58. * k;
        self.c.round(R(x, y + 10., 0.6, 22.), 0., 0x55ffffff);
        let mut now = Default::default();
        unsafe { GetLocalTime(&mut now) };
        self.hit(R(x, y + 2., 96. * k, 38.), Action::Key(78));
        self.c.text(
            R(x, y + 3., 76. * k, 18.),
            &format!("{:02}:{:02}", now.wHour, now.wMinute),
            13. * k,
            WHITE,
        );
        self.c.text(
            R(x, y + 20., 76. * k, 18.),
            &format!(
                "{:02}/{:02} 周{}",
                now.wMonth,
                now.wDay,
                ["日", "一", "二", "三", "四", "五", "六"][now.wDayOfWeek as usize]
            ),
            12. * k,
            WHITE,
        );
        self.c
            .symbol(R(x + 74. * k, y, 20. * k, 42.), "\u{ea8f}", 14. * k, WHITE);
    }
}
