use crate::{model::*, paint::Pixels};
use std::{
    collections::HashMap,
    ptr::{null, null_mut},
    sync::mpsc::{self, Receiver, Sender},
    time::Duration,
};
use windows::{
    Win32::{
        Foundation::{HWND as WH, PROPERTYKEY},
        System::{Com::*, Variant::VARIANT},
        UI::{Accessibility::*, Shell::*},
    },
    core::{GUID, Interface, PWSTR, Result},
};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::Dwm::*,
    System::Threading::*,
    UI::{Shell::ShellExecuteW, WindowsAndMessaging::*},
};
pub fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}
pub fn message(s: &str) {
    unsafe {
        MessageBoxW(
            null_mut(),
            wide(s).as_ptr(),
            wide("Fossil Dock").as_ptr(),
            MB_ICONINFORMATION,
        );
    }
}
pub fn launch(path: &str) {
    unsafe {
        let shell = path.starts_with("shell:");
        let file = wide(if shell { "explorer.exe" } else { path });
        let arg = wide(&format!("\"{path}\""));
        if ShellExecuteW(
            null_mut(),
            null(),
            file.as_ptr(),
            if shell { arg.as_ptr() } else { null() },
            null(),
            SW_SHOWNORMAL,
        ) as usize
            <= 32
        {
            message("无法打开此项目")
        }
    }
}
pub fn init() {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
    }
}
fn string(s: PWSTR) -> String {
    unsafe {
        let text = s.to_string().unwrap_or_default();
        CoTaskMemFree(Some(s.0.cast()));
        text
    }
}
pub fn choose(folder: bool) -> Result<String> {
    unsafe {
        let d: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_INPROC_SERVER)?;
        if folder {
            d.SetOptions(d.GetOptions()? | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM)?
        }
        d.Show(None)?;
        Ok(string(d.GetResult()?.GetDisplayName(SIGDN_FILESYSPATH)?))
    }
}
pub fn catalog() -> Result<Vec<App>> {
    unsafe {
        let folder: IShellItem = SHGetKnownFolderItem(&FOLDERID_AppsFolder, KF_FLAG_DEFAULT, None)?;
        let it: IEnumShellItems = folder.BindToHandler(None, &BHID_EnumItems)?;
        let mut apps = vec![];
        let link = PROPERTYKEY {
            fmtid: GUID::from_u128(0xb9b4b3fc_2b51_4a42_b5d8_324146afcf25),
            pid: 2,
        };
        loop {
            let mut a = [None];
            if it.Next(&mut a, None).is_err() {
                break;
            }
            let Some(item) = a[0].take() else { break };
            let (Ok(name), Ok(id)) = (
                item.GetDisplayName(SIGDN_NORMALDISPLAY),
                item.GetDisplayName(SIGDN_PARENTRELATIVEPARSING),
            ) else {
                continue;
            };
            let (name, id) = (string(name), string(id));
            if name.is_empty() || id.is_empty() {
                continue;
            }
            let exe = item
                .cast::<IShellItem2>()
                .and_then(|v| v.GetString(&link))
                .map(string)
                .unwrap_or_default();
            apps.push(App::new(name, format!(r"shell:AppsFolder\{id}"), exe));
        }
        apps.sort_by_key(|a| (a.letter, a.name.to_lowercase()));
        Ok(apps)
    }
}
#[derive(Clone)]
pub struct Task {
    pub h: usize,
    pub exe: String,
    pub title: String,
    pub appid: String,
}
fn window_id(h: HWND) -> Option<String> {
    unsafe {
        let store: PropertiesSystem::IPropertyStore =
            PropertiesSystem::SHGetPropertyStoreForWindow(WH(h)).ok()?;
        let key = PROPERTYKEY {
            fmtid: GUID::from_u128(0x9f4c2855_9f79_4b39_a8d0_e1d42de1d5f3),
            pid: 5,
        };
        let value = store.GetValue(&key).ok()?;
        let s = StructuredStorage::PropVariantToStringAlloc(&value).ok()?;
        Some(string(s))
    }
}
pub fn tasks() -> Vec<Task> {
    unsafe {
        unsafe extern "system" fn add(h: HWND, data: LPARAM) -> i32 {
            unsafe {
                if IsWindowVisible(h) == 0
                    || GetWindowLongW(h, GWL_EXSTYLE) as u32 & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)
                        != 0
                    || !GetWindow(h, GW_OWNER).is_null()
                {
                    return 1;
                }
                let mut cloaked = 0u32;
                DwmGetWindowAttribute(h, DWMWA_CLOAKED as _, (&mut cloaked as *mut u32).cast(), 4);
                if cloaked != 0 {
                    return 1;
                }
                let mut pid = 0;
                GetWindowThreadProcessId(h, &mut pid);
                if pid == std::process::id() {
                    return 1;
                }
                let proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
                if proc.is_null() {
                    return 1;
                }
                let mut buf = [0; 1024];
                let mut len = 1024;
                let ok = QueryFullProcessImageNameW(proc, 0, buf.as_mut_ptr(), &mut len);
                CloseHandle(proc);
                if ok == 0 {
                    return 1;
                }
                let exe = String::from_utf16_lossy(&buf[..len as usize]).to_lowercase();
                let appid = window_id(h).unwrap_or_default();
                if exe.ends_with("\\explorer.exe") {
                    let n = GetClassNameW(h, buf.as_mut_ptr(), 1024);
                    if String::from_utf16_lossy(&buf[..n as usize]) != "CabinetWClass" {
                        return 1;
                    }
                }
                let n = GetWindowTextW(h, buf.as_mut_ptr(), 1024);
                (*(data as *mut Vec<Task>)).push(Task {
                    h: h as _,
                    exe,
                    appid,
                    title: String::from_utf16_lossy(&buf[..n as usize]),
                });
                1
            }
        }
        let mut v = vec![];
        EnumWindows(Some(add), (&mut v as *mut Vec<Task>) as isize);
        v
    }
}
pub fn matches<'a>(path: &str, apps: &[App], tasks: &'a [Task]) -> Vec<&'a Task> {
    let exe = if path.eq_ignore_ascii_case(TERM) {
        "windowsterminal.exe"
    } else if path.contains("OpenAI.Codex") {
        "codex.exe"
    } else {
        apps.iter()
            .find(|a| a.path == path && !a.exe.is_empty())
            .map_or(path, |a| &a.exe)
    };
    let key = exe.to_lowercase();
    tasks
        .iter()
        .filter(|t| {
            if let Some(id) = path
                .strip_prefix(r"shell:AppsFolder\")
                .filter(|_| !t.appid.is_empty())
            {
                id.eq_ignore_ascii_case(&t.appid)
            } else if key.contains('\\') {
                t.exe == key
            } else {
                t.exe.ends_with(&format!("\\{key}"))
            }
        })
        .collect()
}
pub fn focus(t: &Task) {
    unsafe {
        let h = t.h as HWND;
        if IsWindow(h) == 0 {
            return;
        }
        let minimized = IsIconic(h) != 0;
        if GetForegroundWindow() == h && !minimized {
            if ShowWindowAsync(h, SW_MINIMIZE) == 0 {
                PostMessageW(h, WM_SYSCOMMAND, SC_MINIMIZE as usize, 0);
            }
        } else {
            // Some windows (e.g. Argus) accept activation while still minimized.
            if minimized && ShowWindowAsync(h, SW_RESTORE) == 0 {
                PostMessageW(h, WM_SYSCOMMAND, SC_RESTORE as usize, 0);
            }
            SetForegroundWindow(h);
        }
    }
}
pub struct Tray {
    pub tooltip: String,
    pub id: String,
    pub name: String,
    pub icon: Option<Pixels>,
}
fn key(name: &str) -> String {
    let s = name.trim().to_lowercase();
    for (alias, id) in [
        ("英特尔® 驱动", "dsatray"),
        ("英特尔® graphics", "intelgraphicssoftware"),
        ("ollama", "ollama app"),
        ("微信", "weixin"),
        ("企业微信", "wxwork"),
        ("windows 安全中心", "securityhealthsystray"),
        ("任务管理器", "taskmgr"),
        ("流量监控器", "trafficmonitor"),
        ("windows 命令面板", "microsoft.cmdpal.ui"),
        ("蓝牙设备", "explorer"),
        ("powertoys awake", "powertoys.awake"),
        ("epic games", "epicgameslauncher"),
    ] {
        if s.starts_with(alias) {
            return id.into();
        }
    }
    s.split([' ', '·', '\r', '\n']).next().unwrap_or("").into()
}
fn png(bytes: &[u8]) -> Option<Pixels> {
    let mut dec = png::Decoder::new(bytes);
    dec.set_transformations(png::Transformations::normalize_to_color8());
    let mut reader = dec.read_info().ok()?;
    if reader.output_buffer_size() > 1024 * 1024 {
        return None;
    }
    let mut buf = vec![0; reader.output_buffer_size()];
    let info = reader.next_frame(&mut buf).ok()?;
    let channels = info.color_type.samples();
    if channels < 3 {
        return None;
    }
    let mut data = Vec::new();
    for px in buf.chunks_exact(channels) {
        let a = px.get(3).copied().unwrap_or(255);
        for i in [2, 1, 0] {
            data.push((px[i] as u16 * a as u16 / 255) as u8)
        }
        data.push(a)
    }
    Some(Pixels {
        w: info.width,
        h: info.height,
        data,
    })
}
fn snapshots() -> std::io::Result<HashMap<String, Vec<u8>>> {
    use winreg::{RegKey, enums::*};
    let root =
        RegKey::predef(HKEY_CURRENT_USER).open_subkey(r"Control Panel\NotifyIconSettings")?;
    let mut map = HashMap::new();
    for id in root
        .get_raw_value("UIOrderList")?
        .bytes
        .chunks_exact(8)
        .rev()
    {
        let Ok(k) = root.open_subkey(u64::from_le_bytes(id.try_into().unwrap()).to_string()) else {
            continue;
        };
        let Ok(raw) = k.get_raw_value("IconSnapshot") else {
            continue;
        };
        if raw.bytes.len() > 262144 {
            continue;
        }
        if let Ok(s) = k.get_value::<String, _>("InitialTooltip") {
            map.insert(key(&s), raw.bytes.clone());
        }
        if let Ok(s) = k.get_value::<String, _>("ExecutablePath") {
            map.insert(label(&s).to_lowercase(), raw.bytes);
        }
    }
    Ok(map)
}
fn read_tray() -> Result<(Vec<Tray>, HashMap<String, IUIAutomationElement>)> {
    unsafe {
        let ui: IUIAutomation = CoCreateInstance(&CUIAutomation, None, CLSCTX_INPROC_SERVER)?;
        let cond = ui.CreatePropertyCondition(
            UIA_AutomationIdPropertyId,
            &VARIANT::from("NotifyItemIcon"),
        )?;
        let mut items = vec![];
        let mut elements = HashMap::new();
        let icons = snapshots().unwrap_or_default();
        for cls in ["Shell_TrayWnd", "TopLevelWindowForOverflowXamlIsland"] {
            let shell = FindWindowW(wide(cls).as_ptr(), null());
            if shell.is_null() {
                continue;
            }
            let h = FindWindowExW(
                shell,
                null_mut(),
                wide("Windows.UI.Composition.DesktopWindowContentBridge").as_ptr(),
                null(),
            );
            let Ok(root) = ui.ElementFromHandle(WH(if h.is_null() { shell } else { h })) else {
                continue;
            };
            let Ok(list) = root.FindAll(TreeScope_Descendants, &cond) else {
                continue;
            };
            for i in 0..list.Length()? {
                let Ok(el) = list.GetElement(i) else { continue };
                let tooltip = el.CurrentName().unwrap_or_default().to_string();
                let name = tooltip.lines().next().unwrap_or("").trim().to_string();
                if name.is_empty() {
                    continue;
                }
                let k = key(&name);
                let mut ix = 0;
                while elements.contains_key(&format!("{k}#{ix}")) {
                    ix += 1
                }
                let id = format!("{k}#{ix}");
                elements.insert(id.clone(), el);
                items.push(Tray {
                    tooltip,
                    id,
                    name,
                    icon: icons.get(&k).and_then(|b| png(b)),
                });
            }
        }
        Ok((items, elements))
    }
}
pub fn tray_worker() -> (Sender<(String, bool)>, Receiver<Vec<Tray>>) {
    let (tx, rx) = mpsc::channel::<(String, bool)>();
    let (out, input) = mpsc::channel();
    std::thread::spawn(move || unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        loop {
            let (icons, els) = read_tray().unwrap_or_default();
            if out.send(icons).is_err() {
                break;
            }
            match rx.recv_timeout(Duration::from_secs(12)) {
                Ok((id, right)) => {
                    if let Some(el) = els.get(&id) {
                        let _ = if right {
                            el.cast::<IUIAutomationElement3>()
                                .and_then(|e| e.ShowContextMenu())
                        } else {
                            el.GetCurrentPatternAs::<IUIAutomationInvokePattern>(
                                UIA_InvokePatternId,
                            )
                            .and_then(|p| p.Invoke())
                        };
                    }
                }
                Err(mpsc::RecvTimeoutError::Disconnected) => break,
                _ => {}
            }
        }
    });
    (tx, input)
}

// Keep temporary entries in launch order, independent of EnumWindows Z order.
pub fn sync_running(extra: &mut Vec<String>, pins: &[String], apps: &[App], tasks: &[Task]) {
    let pinned: std::collections::HashSet<_> = pins
        .iter()
        .flat_map(|p| matches(p, apps, tasks))
        .map(|t| t.h)
        .collect();
    let mut current = Vec::new();
    for t in tasks.iter().rev() {
        if pinned.contains(&t.h) || t.title.trim().is_empty() {
            continue;
        }
        let path = format!(r"shell:AppsFolder\{}", t.appid);
        let key = if !t.appid.is_empty() && apps.iter().any(|a| a.path.eq_ignore_ascii_case(&path))
        {
            path
        } else {
            t.exe.clone()
        };
        unique(&mut current, key);
    }
    extra.retain(|p| current.contains(p));
    for p in current {
        unique(extra, p)
    }
}

#[cfg(test)]
mod running_tests {
    use super::*;
    fn task(h: usize, name: &str) -> Task {
        Task {
            h,
            exe: format!(r"c:\tools\{name}.exe"),
            title: name.into(),
            appid: String::new(),
        }
    }
    #[test]
    fn temporary_items_follow_window_lifetime() {
        let mut extra = vec![];
        let pins = vec!["fixed.exe".into()];
        let mut windows = vec![task(3, "second"), task(2, "first"), task(1, "fixed")];
        sync_running(&mut extra, &pins, &[], &windows);
        assert_eq!(extra, [r"c:\tools\first.exe", r"c:\tools\second.exe"]);
        windows.reverse();
        windows.push(task(4, "first"));
        sync_running(&mut extra, &pins, &[], &windows);
        assert_eq!(extra.len(), 2);
        assert_eq!(matches(&extra[0], &[], &windows).len(), 2);
        windows.retain(|t| t.h != 2 && t.h != 4);
        sync_running(&mut extra, &pins, &[], &windows);
        assert_eq!(extra, [r"c:\tools\second.exe"]);
        sync_running(&mut extra, &[], &[], &[]);
        assert!(extra.is_empty());
    }
}
