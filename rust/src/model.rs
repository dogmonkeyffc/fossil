use pinyin::ToPinyin;
use regex::Regex;
use std::{
    collections::{BTreeMap, BTreeSet},
    fs, io,
    path::{Path, PathBuf},
    sync::LazyLock,
};
pub const START: &str = "@start";
pub const SETTINGS: &str = "@settings";
pub const DOWNLOAD: &str = "shell:Downloads";
pub const BIN: &str = "shell:RecycleBinFolder";
pub const TERM: &str = r"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
pub const NAMES: [&str; 12] = [
    "CPU",
    "内存",
    "硬盘温度",
    "硬盘占用",
    "主板温度",
    "GPU 温度",
    "CPU 温度",
    "GPU 占用",
    "显存用量",
    "已用内存",
    "进程数",
    "运行时间",
];
pub const METRICS: [(&str, &[usize]); 8] = [
    ("CPU", &[0, 6]),
    ("内存", &[1, 9]),
    ("硬盘", &[3, 2]),
    ("GPU", &[7, 5]),
    ("显存", &[8]),
    ("主板", &[4]),
    ("进程", &[10]),
    ("运行时间", &[11]),
];
pub struct Config {
    pub root: PathBuf,
    pub pins: Vec<String>,
    pub home: Vec<String>,
    pub groups: BTreeMap<String, String>,
    pub hidden: BTreeSet<String>,
    pub percent: i32,
    pub mask: u32,
    pub win: bool,
}
pub fn local() -> PathBuf {
    PathBuf::from(std::env::var_os("LOCALAPPDATA").expect("LOCALAPPDATA"))
}
pub fn file(root: &Path, key: &str) -> PathBuf {
    root.join(format!("GrantDock.{key}"))
}
fn lines(root: &Path, key: &str) -> Vec<String> {
    fs::read_to_string(file(root, key))
        .unwrap_or_default()
        .trim_start_matches('\u{feff}')
        .lines()
        .filter(|s| !s.is_empty())
        .map(str::to_owned)
        .collect()
}
pub fn unique(v: &mut Vec<String>, path: String) {
    if !v.iter().any(|x| x.eq_ignore_ascii_case(&path)) {
        v.push(path)
    }
}
impl Config {
    pub fn load(root: PathBuf) -> Self {
        let mut pins = lines(&root, "txt");
        if !file(&root, "txt").exists() {
            pins = vec!["explorer.exe".into(), TERM.into(), "notepad.exe".into()]
        }
        let number = |key: &str| {
            lines(&root, key)
                .first()
                .and_then(|s| s.parse::<i32>().ok())
        };
        Self {
            pins,
            home: lines(&root, "home"),
            groups: lines(&root, "groups")
                .iter()
                .filter_map(|s| s.split_once('\t').map(|(k, v)| (k.into(), v.into())))
                .collect(),
            hidden: lines(&root, "hidden-tray.txt").into_iter().collect(),
            percent: number("size")
                .filter(|s| (60..=150).contains(s))
                .unwrap_or(80),
            mask: number("metrics")
                .filter(|s| (0..4096).contains(s))
                .unwrap_or(15) as u32,
            win: !file(&root, "win-off").exists(),
            root,
        }
    }
    pub fn save(&self, key: &str) -> io::Result<()> {
        let data = match key {
            "txt" => self.pins.join("\r\n"),
            "home" => self.home.join("\r\n"),
            "groups" => self
                .groups
                .iter()
                .map(|(k, v)| format!("{k}\t{v}"))
                .collect::<Vec<_>>()
                .join("\r\n"),
            "hidden-tray.txt" => self.hidden.iter().cloned().collect::<Vec<_>>().join("\r\n"),
            "metrics" => self.mask.to_string(),
            "size" => self.percent.to_string(),
            "win-off" => {
                if self.win {
                    let p = file(&self.root, key);
                    return if p.exists() {
                        fs::remove_file(p)
                    } else {
                        Ok(())
                    };
                } else {
                    "off".into()
                }
            }
            _ => unreachable!(),
        };
        let tmp = file(&self.root, &format!("{key}.tmp"));
        fs::write(&tmp, data)?;
        fs::rename(tmp, file(&self.root, key))
    }
    pub fn items(&self) -> Vec<String> {
        [START]
            .into_iter()
            .chain(self.pins.iter().map(String::as_str))
            .chain([DOWNLOAD, BIN, SETTINGS])
            .map(str::to_owned)
            .collect()
    }
}
pub static GROUPS: LazyLock<Vec<(&str, Regex)>> = LazyLock::new(|| {
    include_str!("groups.tsv")
        .lines()
        .map(|s| {
            let (name, pat) = s.split_once('\t').unwrap_or((s, ""));
            (name, Regex::new(&format!("(?i)^({pat})")).unwrap())
        })
        .collect()
});
#[derive(Clone)]
pub struct App {
    pub name: String,
    pub path: String,
    pub exe: String,
    pub group: String,
    pub letter: char,
    keys: Vec<String>,
}
fn compact(s: &str) -> String {
    s.to_lowercase()
        .chars()
        .filter(|c| c.is_alphanumeric())
        .collect()
}
impl App {
    pub fn new(name: String, path: String, exe: String) -> Self {
        let mut full = String::new();
        let mut short = String::new();
        for c in name.chars() {
            if let Some(p) = c.to_pinyin() {
                full.push_str(p.plain());
                short.push_str(p.first_letter())
            } else {
                full.push(c);
            }
        }
        let mut keys = vec![compact(&name), compact(&full), short];
        if path.eq_ignore_ascii_case(TERM) || name == "终端" {
            keys.extend(
                [
                    "终端",
                    "zhongduan",
                    "zd",
                    "terminal",
                    "windowsterminal",
                    "wt",
                    "wtexe",
                ]
                .map(str::to_owned),
            )
        }
        let letter = full
            .chars()
            .next()
            .filter(char::is_ascii_alphabetic)
            .map_or('#', |c| c.to_ascii_uppercase());
        let group = if GROUPS[13].1.is_match(&name) {
            GROUPS[13].0
        } else {
            GROUPS.iter().find(|g| g.1.is_match(&name)).unwrap().0
        };
        Self {
            name,
            path,
            exe,
            keys,
            letter,
            group: group.to_string(),
        }
    }
    pub fn rank(&self, q: &str) -> u8 {
        if q.is_empty() {
            return 0;
        }
        let key = compact(q);
        if key.is_empty() {
            return if self.name.contains(q) { 1 } else { 99 };
        }
        self.keys
            .iter()
            .enumerate()
            .map(|(i, k)| {
                if *k == key {
                    u8::from(i > 0)
                } else if k.starts_with(&key) {
                    2
                } else if k.contains(&key) {
                    3
                } else {
                    99
                }
            })
            .min()
            .unwrap()
    }
}
pub fn label(p: &str) -> String {
    match p {
        START => "开始".into(),
        SETTINGS => "Dock 设置".into(),
        DOWNLOAD => "下载".into(),
        BIN => "回收站".into(),
        _ => Path::new(p)
            .file_stem()
            .and_then(|x| x.to_str())
            .unwrap_or(p)
            .into(),
    }
}
pub fn unit(w: f32, n: usize, percent: i32) -> f32 {
    (percent as f32 * 0.66).min((w - (w * 0.48).min(680.)).max(220.) / (n as f32 + 2.6))
}
pub fn reserve(unit: f32, dpi: f32) -> i32 {
    ((42f32.max(unit * 1.1) + 16.) * dpi).ceil() as i32
}
pub fn allocation(height: i32, screen: i32, available: i32, task_top: Option<i32>) -> (i32, i32) {
    let shared = if task_top == Some(available) {
        (screen - available).max(0)
    } else {
        0
    };
    (available - (height - shared).max(1), available + shared)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn terminal() {
        let t = App::new("Windows Terminal".into(), TERM.into(), String::new());
        for q in ["终端", "zhongduan", "zd", "terminal", "wt"] {
            assert!(t.rank(q) < 2, "{q}")
        }
    }
    #[test]
    fn bottom() {
        assert_eq!(allocation(134, 2160, 2064, Some(2064)), (2026, 2160));
        assert_eq!(allocation(134, 2160, 2160, None), (2026, 2160));
        assert_eq!(allocation(134, 2160, 2000, Some(2064)), (1866, 2000))
    }
    #[test]
    fn fit() {
        for n in 4..24 {
            for w in [768., 1280., 1920.] {
                assert!(unit(w, n, 150) * (n as f32 + 2.) < w)
            }
        }
    }
    #[test]
    fn config_roundtrip() {
        let dir = std::env::temp_dir().join(format!("fossil-test-{}", std::process::id()));
        fs::create_dir_all(&dir).unwrap();
        let mut cfg = Config::load(dir.clone());
        cfg.pins = vec![TERM.into()];
        cfg.home = vec!["C:\\示例".into()];
        cfg.hidden.insert("example#0".into());
        cfg.groups.insert(TERM.into(), "测试".into());
        cfg.percent = 70;
        cfg.mask = 0;
        cfg.win = false;
        let keys = [
            "txt",
            "home",
            "groups",
            "hidden-tray.txt",
            "metrics",
            "size",
            "win-off",
        ];
        for k in keys {
            cfg.save(k).unwrap()
        }
        let copy = Config::load(dir.clone());
        assert_eq!(copy.items(), [START, TERM, DOWNLOAD, BIN, SETTINGS]);
        assert_eq!(copy.home, cfg.home);
        assert_eq!(copy.hidden, cfg.hidden);
        assert_eq!(copy.groups, cfg.groups);
        assert_eq!(copy.mask, 0);
        assert_eq!(copy.percent, 70);
        assert!(!copy.win);
        cfg.win = true;
        cfg.save("win-off").unwrap();
        assert!(Config::load(dir.clone()).win);
        for k in keys {
            let _ = fs::remove_file(file(&dir, k));
        }
        fs::remove_dir(dir).unwrap();
    }
    #[test]
    fn search() {
        let a = App::new(
            "文件资源管理器".into(),
            "explorer.exe".into(),
            String::new(),
        );
        assert!(a.rank("文件") < a.rank("管理"));
        assert!(a.rank("wjzyglq") < 2);
        assert_eq!(a.rank("filez"), 99);
        assert_eq!(a.group, "文件与云盘");
    }
    #[test]
    fn pills() {
        for scale in [1., 1.5, 2.] {
            for pct in [60, 70, 80, 150] {
                let u = unit(1920., 10, pct);
                assert!(reserve(u, scale) as f32 >= 58. * scale);
            }
        }
    }
}
