// SPDX-License-Identifier: MPL-2.0
// Hardware protocols adapted from LibreHardwareMonitor v0.9.6 (MPL-2.0).
// Copyright LibreHardwareMonitor contributors and Michael Möller.
// https://mozilla.org/MPL/2.0/
#![windows_subsystem = "windows"]
use std::{
    ptr::{null, null_mut},
    thread::sleep,
    time::Duration,
};
use windows_sys::Win32::{
    Foundation::*,
    Storage::FileSystem::*,
    System::{
        IO::DeviceIoControl, Memory::*, SystemInformation::GetSystemTimeAsFileTime, Threading::*,
    },
};
use winreg::{RegKey, enums::HKEY_LOCAL_MACHINE};

fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}
struct Handle(HANDLE);
impl Drop for Handle {
    fn drop(&mut self) {
        unsafe {
            CloseHandle(self.0);
        }
    }
}

struct Module(Handle);
impl Module {
    fn open(bytes: &[u8]) -> Option<Self> {
        let h = unsafe {
            CreateFileW(
                wide(r"\\?\GLOBALROOT\Device\PawnIO").as_ptr(),
                3,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                null(),
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                null_mut(),
            )
        };
        if h == INVALID_HANDLE_VALUE {
            return None;
        }
        let m = Self(Handle(h));
        m.request(0x821, bytes, false)?;
        Some(m)
    }
    fn request(&self, op: u32, data: &[u8], read: bool) -> Option<u64> {
        let mut out = 0u64;
        let mut len = 0;
        let size = if read { 8 } else { 0 };
        let ok = unsafe {
            DeviceIoControl(
                self.0.0,
                (41394 << 16) | (op << 2),
                data.as_ptr().cast(),
                data.len() as u32,
                (&mut out as *mut u64).cast(),
                size,
                &mut len,
                null_mut(),
            )
        };
        (ok != 0 && len == size).then_some(out)
    }
    fn call(&self, name: &str, args: &[u64], read: bool) -> Option<u64> {
        let mut buf = [0u8; 48];
        buf[..name.len()].copy_from_slice(name.as_bytes());
        for (slot, arg) in buf[32..].chunks_exact_mut(8).zip(args) {
            slot.copy_from_slice(&arg.to_le_bytes())
        }
        self.request(0x841, &buf[..32 + 8 * args.len()], read)
    }
    fn select(&self, port: u64, v: u64) -> Option<u64> {
        self.call("ioctl_pio_outb", &[port, v], false)
    }
    fn input(&self, port: u64) -> Option<u64> {
        self.call("ioctl_pio_inb", &[port], true)
    }
}

// Serialize with other monitors. Never force access to a busy EC.
fn locked<T>(name: &str, f: impl FnOnce() -> Option<T>) -> Option<T> {
    unsafe {
        let h = CreateMutexW(null(), 0, wide(name).as_ptr());
        if h.is_null() {
            return None;
        }
        let h = Handle(h);
        match WaitForSingleObject(h.0, 100) {
            WAIT_OBJECT_0 | WAIT_ABANDONED => {}
            _ => return None,
        }
        let result = f();
        ReleaseMutex(h.0);
        result
    }
}
fn decode_cpu(raw: u32) -> Option<u32> {
    let eighths = (raw >> 21).checked_sub(if raw & 0x80000 != 0 { 392 } else { 0 })?;
    let c = (eighths + 4) / 8;
    (1..=125).contains(&c).then_some(c)
}
fn cpu(m: &Module) -> Option<u32> {
    locked(r"Global\Access_PCI", || {
        decode_cpu(m.call("ioctl_read_smn", &[0x59800], true)? as u32)
    })
}
const ISA: &str = r"Global\Access_ISABUS.HTP.Method";
fn board_module() -> Option<Module> {
    let m = Module::open(include_bytes!("../../target/pawn/LpcIO.bin"))?;
    locked(ISA, || {
        for (slot, port) in [(0, 0x2e), (1, 0x4e)] {
            m.call("ioctl_select_slot", &[slot], false)?;
            m.select(port, 0x87)?;
            let verified = (|| {
                m.select(port, 0x87)?;
                if m.call("ioctl_superio_inw", &[0x20], true)? != 0xd592 {
                    return None;
                }
                m.call("ioctl_find_bars", &[], false)?;
                m.call("ioctl_superio_outb", &[7, 11], false)?;
                (m.call("ioctl_superio_inw", &[0x60], true)? == 0xa20).then_some(())
            })();
            m.select(port, 0xaa)?;
            if verified.is_some() {
                return Some(m);
            }
        }
        None
    })
}
fn board(m: &Module) -> Option<u32> {
    locked(ISA, || {
        // NCT6687D, System channel 1 at 0x102. Only select page/index.
        if m.input(0xa24)? != 0xff {
            return None;
        }
        m.select(0xa24, 1)?;
        let value = (|| {
            m.select(0xa25, 2)?;
            let whole = m.input(0xa26)?;
            m.select(0xa25, 3)?;
            let fraction = m.input(0xa26)?;
            (1..=110)
                .contains(&whole)
                .then_some((whole + (fraction >> 7)) as u32)
        })();
        m.select(0xa24, 0xff)?;
        value
    })
}
fn hardware(key: &str, value: &str) -> String {
    RegKey::predef(HKEY_LOCAL_MACHINE)
        .open_subkey(format!(r"HARDWARE\DESCRIPTION\System\{key}"))
        .and_then(|k| k.get_value(value))
        .unwrap_or_default()
}
fn now() -> u64 {
    let mut ft = FILETIME::default();
    unsafe { GetSystemTimeAsFileTime(&mut ft) };
    ((ft.dwHighDateTime as u64) << 32) + ft.dwLowDateTime as u64 + 504911232000000000
}
// Count missed samples rather than elapsed wall time across suspend/resume.
#[derive(Default)]
struct Heartbeat {
    last: u64,
    missed: u8,
}
impl Heartbeat {
    fn alive(&mut self, ticks: u64) -> bool {
        self.missed = if self.last == ticks { self.missed + 1 } else { 0 };
        self.last = ticks;
        self.missed < 6
    }
}
fn run(id: String) {
    if id.len() != 32 || !id.bytes().all(|b| b.is_ascii_hexdigit()) {
        return;
    }
    let name = wide(&format!(r"Local\GrantDock-{id}"));
    unsafe {
        let h = OpenFileMappingW(FILE_MAP_WRITE | FILE_MAP_READ, 0, name.as_ptr());
        if h.is_null() {
            return;
        }
        let h = Handle(h);
        let view = MapViewOfFile(h.0, FILE_MAP_WRITE | FILE_MAP_READ, 0, 0, 32);
        let p = view.Value.cast::<u32>();
        if p.is_null() {
            return;
        }
        let supported_cpu =
            hardware(r"CentralProcessor\0", "ProcessorNameString").contains("Ryzen 7 5800X ");
        let supported_board =
            hardware("BIOS", "BaseBoardProduct") == "MAG B550M MORTAR WIFI (MS-7C94)";
        let mut heartbeat = Heartbeat::default();
        let (mut amd, mut lpc) = (None, None);
        loop {
            let mask = p.add(2).read_volatile() & 80;
            if mask == 0 || !heartbeat.alive(p.cast::<u64>().read_volatile()) {
                break;
            }
            let mut t = [0, 0];
            if supported_cpu && mask & 64 != 0 {
                if amd.is_none() {
                    amd = Module::open(include_bytes!("../../target/pawn/AMDFamily17.bin"))
                }
                t[0] = amd.as_ref().and_then(cpu).unwrap_or_default();
            }
            if supported_board && mask & 16 != 0 {
                if lpc.is_none() {
                    lpc = board_module()
                }
                t[1] = lpc.as_ref().and_then(board).unwrap_or_default();
            }
            p.add(3).write_volatile(t[0]);
            p.add(4).write_volatile(t[1]);
            p.add(6).cast::<u64>().write_volatile(now());
            sleep(Duration::from_secs(2));
        }
        UnmapViewOfFile(view);
    }
}
fn main() {
    if let Some(id) = std::env::args().nth(1) {
        run(id)
    }
}
#[test]
fn ryzen_temperature() {
    assert_eq!(decode_cpu(400 << 21), Some(50));
    assert_eq!(decode_cpu((792 << 21) | 0x80000), Some(50));
    assert_eq!(decode_cpu(0), None);
    assert_eq!(decode_cpu(u32::MAX), None);
}
#[test]
fn heartbeat_recovers_after_suspend_and_expires_on_exit() {
    let mut h = Heartbeat::default();
    assert!(h.alive(100));
    assert!(h.alive(100));
    assert!(h.alive(9000000000));
    for _ in 0..5 {
        assert!(h.alive(9000000000));
    }
    assert!(!h.alive(9000000000));
}
