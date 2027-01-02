use crate::shell::{init, wide};
use std::{
    ptr::{null, null_mut},
    sync::{
        Arc,
        atomic::{AtomicU32, Ordering},
        mpsc,
    },
    time::Duration,
};
use windows::Win32::{
    Media::Audio::{Endpoints::IAudioEndpointVolume, *},
    System::Com::*,
};
use windows_sys::Win32::{
    Foundation::*,
    Storage::FileSystem::*,
    System::{IO::DeviceIoControl, Memory::*, Performance::*, SystemInformation::*},
    UI::Shell::ShellExecuteW,
};
pub fn audio() -> windows::core::Result<IAudioEndpointVolume> {
    unsafe {
        let dev: IMMDeviceEnumerator = CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL)?;
        dev.GetDefaultAudioEndpoint(eRender, eMultimedia)?
            .Activate(CLSCTX_ALL, None)
    }
}
pub fn volume() -> (i32, bool) {
    unsafe {
        audio()
            .map(|a| {
                (
                    (a.GetMasterVolumeLevelScalar().unwrap_or(0.) * 100.).round() as i32,
                    a.GetMute().unwrap_or_default().as_bool(),
                )
            })
            .unwrap_or((0, true))
    }
}
pub fn set_volume(v: i32) {
    unsafe {
        if let Ok(a) = audio() {
            if v < 0 {
                let _ = a.SetMute(!a.GetMute().unwrap_or_default().as_bool(), null());
            } else {
                let _ = a.SetMasterVolumeLevelScalar(v.clamp(0, 100) as f32 / 100., null());
            }
        }
    }
}
fn device(path: &str, code: u32, query: &[u8]) -> Option<[u8; 1024]> {
    unsafe {
        let h = CreateFileW(
            wide(path).as_ptr(),
            0,
            3,
            null(),
            OPEN_EXISTING,
            0,
            null_mut(),
        );
        if h == INVALID_HANDLE_VALUE {
            return None;
        }
        let mut data = [0u8; 1024];
        let mut n = 0;
        let ok = DeviceIoControl(
            h,
            code,
            query.as_ptr().cast(),
            query.len() as _,
            data.as_mut_ptr().cast(),
            1024,
            &mut n,
            null_mut(),
        );
        CloseHandle(h);
        (ok != 0 && n >= 12).then_some(data)
    }
}
fn disk() -> u32 {
    let drive = std::env::var("SystemDrive").unwrap_or_else(|_| "C:".into());
    device(&format!(r"\\.\{drive}"), 0x560000, &[])
        .map(|d| u32::from_le_bytes(d[8..12].try_into().unwrap()))
        .unwrap_or(0)
}
fn disk_temperature(index: u32) -> Option<i32> {
    let mut q = [0; 12];
    q[0] = 52;
    let b = device(&format!(r"\\.\PhysicalDrive{index}"), 0x2d1400, &q)?;
    let t = i16::from_le_bytes([b[26], b[27]]) as i32;
    (1..150).contains(&t).then_some(t)
}
struct Query {
    q: PDH_HQUERY,
    counters: [PDH_HCOUNTER; 5],
}
impl Drop for Query {
    fn drop(&mut self) {
        unsafe {
            PdhCloseQuery(self.q);
        }
    }
}
impl Query {
    fn new(mask: u32) -> Self {
        unsafe {
            let mut q = null_mut();
            let mut counters = [null_mut(); 5];
            PdhOpenQueryW(null(), 0, &mut q);
            for (i, (bit, path)) in [
                (0, r"\Processor(_Total)\% Processor Time"),
                (3, r"\PhysicalDisk(*)\% Idle Time"),
                (7, r"\GPU Engine(*)\Utilization Percentage"),
                (8, r"\GPU Adapter Memory(*)\Dedicated Usage"),
                (10, r"\System\Processes"),
            ]
            .iter()
            .enumerate()
            {
                if mask & (1 << bit) != 0 {
                    PdhAddEnglishCounterW(q, wide(path).as_ptr(), 0, &mut counters[i]);
                }
            }
            PdhCollectQueryData(q);
            Self { q, counters }
        }
    }
    fn read(&self, i: usize) -> Vec<(String, f64)> {
        unsafe {
            let h = self.counters[i];
            if h.is_null() {
                return vec![];
            }
            let fmt = PDH_FMT_DOUBLE | 0x8000;
            if i == 0 || i == 4 {
                let mut v = PDH_FMT_COUNTERVALUE::default();
                return if PdhGetFormattedCounterValue(h, fmt, null_mut(), &mut v) == 0 {
                    vec![(String::new(), v.Anonymous.doubleValue)]
                } else {
                    vec![]
                };
            }
            let (mut bytes, mut count) = (0, 0);
            PdhGetFormattedCounterArrayW(h, fmt, &mut bytes, &mut count, null_mut());
            if bytes == 0 || bytes > 8_000_000 {
                return vec![];
            }
            let mut buf = vec![0u64; (bytes as usize).div_ceil(8)];
            let ptr = buf.as_mut_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>();
            if PdhGetFormattedCounterArrayW(h, fmt, &mut bytes, &mut count, ptr) != 0 {
                return vec![];
            }
            std::slice::from_raw_parts(ptr, count as usize)
                .iter()
                .filter(|e| e.FmtValue.CStatus <= 1)
                .map(|e| {
                    (
                        windows::core::PWSTR(e.szName)
                            .to_string()
                            .unwrap_or_default(),
                        e.FmtValue.Anonymous.doubleValue,
                    )
                })
                .collect()
        }
    }
}
// Same 32-byte, per-launch memory layout as the Rust sensor helper.
struct Hardware(HANDLE, MEMORY_MAPPED_VIEW_ADDRESS);
impl Hardware {
    fn start(mask: u32) -> Option<Self> {
        unsafe {
            let path = std::env::current_exe()
                .ok()?
                .parent()?
                .join("hardware/DockSensors.exe");
            if !path.is_file()
                || winreg::RegKey::predef(winreg::enums::HKEY_LOCAL_MACHINE)
                    .open_subkey(r"SYSTEM\CurrentControlSet\Services\PawnIO")
                    .is_err()
            {
                return None;
            }
            let id = format!("{:032x}", CoCreateGuid().ok()?.to_u128());
            let h = CreateFileMappingW(
                INVALID_HANDLE_VALUE,
                null(),
                PAGE_READWRITE,
                0,
                32,
                wide(&format!(r"Local\GrantDock-{id}")).as_ptr(),
            );
            if h.is_null() {
                return None;
            }
            let view = MapViewOfFile(h, FILE_MAP_ALL_ACCESS, 0, 0, 32);
            if view.Value.is_null() {
                CloseHandle(h);
                return None;
            }
            let m = Self(h, view);
            m.poll(mask);
            if ShellExecuteW(
                null_mut(),
                wide("runas").as_ptr(),
                wide(&path.to_string_lossy()).as_ptr(),
                wide(&id).as_ptr(),
                null(),
                0,
            ) as usize
                <= 32
            {
                return None;
            }
            Some(m)
        }
    }
    fn poll(&self, mask: u32) -> (i32, i32) {
        unsafe {
            let p = self.1.Value.cast::<u32>();
            let mut ft = FILETIME::default();
            GetSystemTimeAsFileTime(&mut ft);
            let now =
                ((ft.dwHighDateTime as u64) << 32) + ft.dwLowDateTime as u64 + 504911232000000000;
            p.cast::<u64>().write_volatile(now);
            p.add(2).write_volatile(mask & 80);
            if now.abs_diff(p.add(6).cast::<u64>().read_volatile()) > 80000000 {
                return (0, 0);
            }
            (p.add(3).read_volatile() as _, p.add(4).read_volatile() as _)
        }
    }
}
impl Drop for Hardware {
    fn drop(&mut self) {
        unsafe {
            self.poll(0);
            UnmapViewOfFile(self.1);
            CloseHandle(self.0);
        }
    }
}
pub type Values = [String; 12];
pub fn worker(mask: Arc<AtomicU32>, live: bool) -> mpsc::Receiver<Values> {
    let (tx, rx) = mpsc::channel();
    std::thread::spawn(move || unsafe {
        init();
        let mut prev = 0;
        let mut query = Query::new(0);
        let disk = disk();
        let mut helper = None;
        let mut gpu = crate::gpu::Intel::default();
        loop {
            let bits = mask.load(Ordering::Relaxed);
            let mut v = std::array::from_fn(|_| "—".into());
            if prev != bits {
                query = Query::new(bits);
                if bits & 80 == 0 {
                    helper = None
                } else if live && prev & 80 == 0 {
                    helper = Hardware::start(bits)
                }
                prev = bits;
            }
            if let Some(ref m) = helper {
                let (cpu, board) = m.poll(bits);
                for (i, t) in [(6, cpu), (4, board)] {
                    if (1..150).contains(&t) {
                        v[i] = format!("{t}°C");
                    }
                }
            }
            PdhCollectQueryData(query.q);
            if let Some((_, n)) = query.read(0).first() {
                v[0] = format!("{n:.0}%")
            }
            let mut mem = MEMORYSTATUSEX {
                dwLength: size_of::<MEMORYSTATUSEX>() as _,
                ..Default::default()
            };
            if GlobalMemoryStatusEx(&mut mem) != 0 {
                v[1] = format!("{}%", mem.dwMemoryLoad);
                v[9] = format!(
                    "{:.1}G",
                    (mem.ullTotalPhys - mem.ullAvailPhys) as f64 / 1073741824.
                )
            }
            if bits & 4 != 0 {
                if let Some(t) = disk_temperature(disk) {
                    v[2] = format!("{t}°C")
                }
            }
            if let Some((_, n)) = query
                .read(1)
                .into_iter()
                .find(|(name, _)| name.split(' ').next() == Some(&disk.to_string()))
            {
                v[3] = format!("{:.0}%", (100. - n).clamp(0., 100.))
            }
            if bits & 32 != 0 {
                if let Some(t) = gpu.temp() {
                    v[5] = format!("{t}°C")
                }
            }
            let mut engines = std::collections::HashMap::new();
            for (name, n) in query.read(2) {
                if let Some((_, eng)) = name.split_once("luid_") {
                    *engines.entry(eng.to_owned()).or_insert(0.) += n;
                }
            }
            if let Some(n) = engines.into_values().reduce(f64::max) {
                v[7] = format!("{:.0}%", n.min(100.))
            }
            if let Some(n) = query.read(3).iter().map(|x| x.1).reduce(|a, b| a + b) {
                v[8] = format!("{:.1}G", n / 1073741824.)
            }
            if let Some((_, n)) = query.read(4).first() {
                v[10] = format!("{n:.0}")
            }
            let minutes = GetTickCount64() / 60000;
            v[11] = if minutes >= 1440 {
                format!("{}天{}时", minutes / 1440, minutes / 60 % 24)
            } else {
                format!("{}:{:02}", minutes / 60, minutes % 60)
            };
            if tx.send(v).is_err() {
                break;
            }
            std::thread::sleep(Duration::from_secs(1));
        }
    });
    rx
}
