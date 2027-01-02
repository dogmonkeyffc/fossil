use crate::{
    model::*,
    paint::*,
    ui::{Action as A, Data, Page::*, View},
};
impl View {
    pub fn panel(&mut self, d: &mut Data) {
        let (w, h) = self.dims();
        self.c.glass(R(0., 0., w, h), 18.);
        self.c.round(R(1., 1., w - 2., h - 2.), 17., 0xfb22252c);
        if self.group_target.is_some() {
            self.c
                .text(R(0., h / 2. - 85., w, 34.), "新建分组", 19., WHITE);
            self.c.round(R(80., h / 2. - 36., w - 160., 44.), 10., CARD);
            self.c
                .text(R(84., h / 2. - 36., w - 168., 44.), &self.query, 16., WHITE);
            self.c.text(
                R(0., h / 2. + 20., w, 34.),
                "输入名称后按 Enter 保存，Esc 取消",
                13.,
                MUTED,
            );
            return;
        }
        let settings = matches!(self.page, General | Pins | Tray);
        if settings {
            self.hits.push((R(0., 0., w, 56.), A::Drag));
            self.c
                .left(R(24., 10., w - 80., 40.), "Dock 设置", 20., WHITE);
            for (i, (name, page)) in [("通用", General), ("启动器首页", Pins), ("托盘图标", Tray)]
                .into_iter()
                .enumerate()
            {
                let width = (w - 48.) / 3.;
                self.button(
                    R(24. + i as f32 * width, 60., width - 3., 34.),
                    name,
                    A::Tab(page),
                    self.page == page,
                );
            }
        }
        if !matches!(self.page, Home | Groups | Apps) {
            self.button(R(w - 48., 13., 32., 32.), "×", A::Close, false)
        }
        match self.page {
            General => {
                for (i, (s, value)) in [
                    ("Dock 大小", format!("{}%", d.cfg.percent)),
                    (
                        "Win 和 Win + A",
                        if d.cfg.win {
                            "已开启".into()
                        } else {
                            "已关闭".into()
                        },
                    ),
                    ("首页固定项", format!("{} 项", d.draft.len())),
                ]
                .into_iter()
                .enumerate()
                {
                    let y = 110. + i as f32 * 60.;
                    self.c.round(R(24., y, w - 48., 54.), 12., CARD);
                    self.c.left(R(42., y, 220., 54.), s, 15., WHITE);
                    if i == 0 {
                        self.button(R(w - 185., y + 10., 35., 34.), "−", A::Scale(-10), false);
                        self.c.text(R(w - 150., y, 70., 54.), &value, 15., WHITE);
                        self.button(R(w - 80., y + 10., 35., 34.), "+", A::Scale(10), false)
                    } else {
                        self.button(
                            R(w - 150., y + 10., 106., 34.),
                            &value,
                            if i == 1 { A::Win } else { A::Tab(Pins) },
                            true,
                        )
                    }
                }
                self.c
                    .left(R(26., 294., w - 52., 34.), "系统监视", 16., WHITE);
                let col = (w - 48.) / 4.;
                for (i, name) in NAMES.iter().enumerate() {
                    let on = d.cfg.mask & (1 << i) != 0;
                    self.button(
                        R(
                            24. + (i % 4) as f32 * col,
                            336. + (i / 4) as f32 * 42.,
                            col - 5.,
                            36.,
                        ),
                        &format!("{} {name}", if on { "✓" } else { "＋" }),
                        A::Metric(i),
                        on,
                    );
                }
                self.c.left(
                    R(26., 470., w - 170., 35.),
                    if d.live {
                        "独立温度采集需要管理员授权"
                    } else {
                        "预览模式 · 使用设置副本，不接管系统"
                    },
                    12.,
                    MUTED,
                );
                if d.live {
                    self.button(R(w - 140., 470., 110., 32.), "重新授权", A::Retry, false)
                }
                self.c.left(
                    R(26., h - 58., w - 180., 35.),
                    "Fossil   /   Rust",
                    13.,
                    MUTED,
                );
                self.button(R(w - 140., h - 58., 116., 35.), "退出 Dock", A::Quit, false);
            }
            Tray | Overflow => {
                let edit = self.page == Tray;
                let top = if edit { 115. } else { 58. };
                if !edit {
                    self.c.left(R(20., 8., 210., 40.), "收起的图标", 16., WHITE)
                }
                let rows = ((h - top - 62.) / 79.).max(1.) as usize;
                let cols = ((w - 36.) / 90.).max(1.) as usize;
                let list: Vec<_> = d
                    .tray
                    .iter()
                    .filter(|t| edit || d.cfg.hidden.contains(&t.id))
                    .collect();
                self.limit(list.len().div_ceil(cols), rows);
                for (i, t) in list
                    .iter()
                    .skip(self.scroll * cols)
                    .take(rows * cols)
                    .enumerate()
                {
                    let cell = (w - 36.) / cols as f32;
                    let x = 18. + (i % cols) as f32 * cell;
                    let y = top + (i / cols) as f32 * 79.;
                    let on = !d.cfg.hidden.contains(&t.id);
                    let r = R(x, y, cell - 4., 75.);
                    if on {
                        self.c.round(r, 9., CARD)
                    }
                    self.hit(
                        r,
                        if edit {
                            A::Toggle(t.id.clone())
                        } else {
                            A::TrayIcon(t.id.clone())
                        },
                    );
                    if !self.c.image(
                        R(x + cell / 2. - 16., y + 9., 30., 30.),
                        &format!("tray:{}", t.id),
                        t.icon.as_ref(),
                    ) {
                        self.c.symbol(R(x, y, cell, 44.), "\u{e71d}", 20., MUTED)
                    }
                    if on {
                        self.c.text(R(x + cell - 25., y, 20., 22.), "✓", 14., BLUE)
                    }
                    self.c.text(
                        R(x + 3., y + 43., cell - 10., 25.),
                        &short(&t.name, 8),
                        12.,
                        WHITE,
                    )
                }
                if edit {
                    self.button(
                        R(w - 224., h - 50., 92., 32.),
                        "全部收起",
                        A::All(false),
                        false,
                    );
                    self.button(
                        R(w - 124., h - 50., 100., 32.),
                        "全部显示",
                        A::All(true),
                        true,
                    )
                } else {
                    self.button(R(20., h - 48., 100., 32.), "管理图标", A::Tab(Tray), false)
                }
            }
            Center => {
                self.c.left(R(22., 10., 220., 40.), "控制中心", 19., WHITE);
                for (i, (s, uri)) in [
                    ("网络", "ms-settings:network"),
                    ("蓝牙", "ms-settings:bluetooth"),
                    ("显示", "ms-settings:display"),
                    ("声音", "ms-settings:sound"),
                ]
                .into_iter()
                .enumerate()
                {
                    self.button(
                        R(
                            20. + (i % 2) as f32 * 166.,
                            60. + (i / 2) as f32 * 58.,
                            158.,
                            50.,
                        ),
                        s,
                        A::Launch(uri.into()),
                        false,
                    )
                }
                let (vol, mute) = d.volume;
                self.button(
                    R(20., 184., 82., 34.),
                    if mute { "取消静音" } else { "静音" },
                    A::Volume(-1),
                    mute,
                );
                for i in 0..=20 {
                    let r = R(112. + i as f32 * 9., 184., 9., 34.);
                    self.hits.push((r, A::Volume(i * 5)));
                    self.c.round(
                        R(r.0, 198., 9., 6.),
                        1.,
                        if i * 5 <= vol { BLUE } else { CARD },
                    )
                }
                self.c
                    .text(R(301., 184., 52., 34.), &format!("{vol}%"), 13., WHITE);
                for (i, (s, key)) in [("上一首", 177), ("播放 / 暂停", 179), ("下一首", 176)]
                    .into_iter()
                    .enumerate()
                {
                    self.button(
                        R(20. + i as f32 * 112., 238., 104., 40.),
                        s,
                        A::Key(key),
                        false,
                    )
                }
            }
            Pins => {
                let half = w / 2.;
                self.search_box(R(24., 110., half - 36., 36.));
                self.c.left(
                    R(half + 10., 110., half - 30., 36.),
                    &format!("首页顺序  ·  {}", d.draft.len()),
                    15.,
                    WHITE,
                );
                let paths = d.search(&self.query, false);
                let rows = ((h - 220.) / 42.).max(1.) as usize;
                self.limit(paths.len().max(d.draft.len()), rows);
                let draft = d.draft.clone();
                for col in 0..2 {
                    let list = if col == 0 { &paths } else { &draft };
                    let offset = self.scroll.min(list.len().saturating_sub(rows));
                    for (i, path) in list.iter().enumerate().skip(offset).take(rows) {
                        let x = if col == 0 { 24. } else { half + 10. };
                        let y = 155. + (i - offset) as f32 * 42.;
                        let width = half - 36.;
                        let action = A::Add(path.clone());
                        if col == 0 {
                            if i == offset {
                                self.first = Some(action.clone())
                            }
                            self.hit(R(x, y, width, 40.), action)
                        }
                        d.draw_icon(&mut self.c, R(x + 5., y + 7., 26., 26.), path);
                        self.c.left(
                            R(x + 38., y, width - if col == 0 { 70. } else { 137. }, 40.),
                            &d.name(path),
                            12.,
                            WHITE,
                        );
                        if col == 0 {
                            self.c.text(
                                R(x + width - 30., y, 28., 40.),
                                if d.draft.contains(path) { "✓" } else { "＋" },
                                17.,
                                BLUE,
                            )
                        } else {
                            for (j, (s, delta)) in
                                [("↑", -1), ("↓", 1), ("×", 0)].into_iter().enumerate()
                            {
                                self.button(
                                    R(x + width - 91. + j as f32 * 31., y + 5., 28., 30.),
                                    s,
                                    A::Move(i, delta),
                                    false,
                                )
                            }
                        }
                    }
                }
                self.button(R(24., h - 52., 94., 34.), "添加文件", A::Pick(false), false);
                self.button(
                    R(124., h - 52., 112., 34.),
                    "添加文件夹",
                    A::Pick(true),
                    false,
                );
                self.button(R(w - 195., h - 52., 80., 34.), "取消", A::Close, false);
                self.button(R(w - 108., h - 52., 84., 34.), "保存", A::Save, true);
            }
            Home | Apps | Groups => {
                self.search_box(R(20., 17., w - 340., 40.));
                for (i, (name, page)) in [("已固定", Home), ("A–Z", Apps), ("自定义分组", Groups)]
                    .into_iter()
                    .enumerate()
                {
                    self.button(
                        R(w - 308. + i as f32 * 96., 17., 92., 40.),
                        name,
                        A::Tab(page),
                        self.page == page,
                    )
                }
                let groups = self.page == Groups && self.query.is_empty();
                let az = self.page == Apps && self.query.is_empty();
                let start = if groups { 166. } else { 20. };
                let paths = if self.page == Home && self.query.is_empty() {
                    d.cfg.home.clone()
                } else {
                    d.search(&self.query, groups)
                };
                if groups {
                    let mut gs = d.groups();
                    gs.retain(|g| d.apps.iter().any(|a| d.group(a) == g));
                    gs.insert(0, "全部应用".into());
                    let step = ((h - 94.) / gs.len() as f32).min(36.);
                    for (i, g) in gs.iter().enumerate() {
                        let key = if i == 0 { String::new() } else { g.clone() };
                        self.button(
                            R(16., 80. + step * i as f32, 138., step - 2.),
                            g,
                            A::Group(key.clone()),
                            key == d.group,
                        )
                    }
                }
                let width = w - start - if az { 56. } else { 20. };
                let cols = (width / 100.).max(1.) as usize;
                let rows = ((h - 102.) / 92.).max(1.) as usize;
                let cw = width / cols as f32;
                self.limit(paths.len().div_ceil(cols), rows);
                if az {
                    let step = (h - 90.) / 27.;
                    for (i, ch) in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ".chars().enumerate() {
                        let r = R(w - 45., 76. + i as f32 * step, 31., step);
                        let idx = d.apps.iter().position(|a| a.letter == ch);
                        if let Some(j) = idx {
                            self.hit(r, A::Scroll((j / cols) as i32))
                        }
                        self.c.text(
                            r,
                            &ch.to_string(),
                            11.,
                            if idx.is_some() { BLUE } else { 0xff626a77 },
                        );
                    }
                }
                if paths.is_empty() {
                    self.c.text(
                        R(start, 120., width, 80.),
                        if self.query.is_empty() {
                            "暂无固定项"
                        } else {
                            "没有匹配的应用"
                        },
                        15.,
                        MUTED,
                    )
                }
                for (i, p) in paths
                    .iter()
                    .skip(self.scroll * cols)
                    .take(rows * cols)
                    .enumerate()
                {
                    let x = start + (i % cols) as f32 * cw;
                    let y = 80. + (i / cols) as f32 * 92.;
                    let a = A::Launch(p.clone());
                    if i == 0 {
                        self.first = Some(a.clone())
                    }
                    self.hit(R(x, y, cw - 3., 88.), a);
                    d.draw_icon(&mut self.c, R(x + cw / 2. - 24., y + 6., 46., 46.), p);
                    self.c.text(
                        R(x + 1., y + 54., cw - 5., 29.),
                        &short(&d.name(p), 13),
                        12.,
                        WHITE,
                    );
                }
            }
            Dock => {}
        }
        if self.max > 0 {
            let track = h - 180.;
            let length = (track / (self.max + 1) as f32).max(18.);
            self.c.round(
                R(
                    w - 9.,
                    110. + (track - length) * self.scroll as f32 / self.max as f32,
                    3.,
                    length,
                ),
                1.5,
                0x68ffffff,
            )
        }
    }
    fn limit(&mut self, total: usize, rows: usize) {
        self.max = total.saturating_sub(rows);
        self.scroll = self.scroll.min(self.max)
    }
    fn search_box(&mut self, r: R) {
        self.c.round(r, 10., CARD);
        self.c.symbol(R(r.0, r.1, 38., r.3), "\u{e721}", 14., MUTED);
        self.c.left(
            R(r.0 + 38., r.1, r.2 - 70., r.3),
            if self.query.is_empty() {
                "搜索应用、拼音或首字母"
            } else {
                &self.query
            },
            13.,
            if self.query.is_empty() { MUTED } else { WHITE },
        );
        if !self.query.is_empty() {
            self.button(
                R(r.0 + r.2 - 30., r.1 + 4., 26., r.3 - 8.),
                "×",
                A::Clear,
                false,
            )
        }
    }
}
fn short(s: &str, n: usize) -> String {
    if s.chars().count() > n {
        format!("{}…", s.chars().take(n - 1).collect::<String>())
    } else {
        s.into()
    }
}
