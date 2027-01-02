use std::ptr::null_mut;
use windows_sys::Win32::{Foundation::*, System::LibraryLoader::*};
#[derive(Default)]
pub struct Intel {
    dll: HMODULE,
    sensor: usize,
    skip: u32,
}
impl Drop for Intel {
    fn drop(&mut self) {
        if !self.dll.is_null() {
            unsafe {
                FreeLibrary(self.dll);
            }
        }
    }
}
impl Intel {
    pub fn temp(&mut self) -> Option<i32> {
        unsafe {
            if self.skip > 0 {
                self.skip -= 1;
                return None;
            }
            self.skip = 30;
            if self.dll.is_null() {
                self.dll = LoadLibraryExW(
                    windows_sys::core::w!("ze_loader.dll"),
                    null_mut(),
                    LOAD_LIBRARY_SEARCH_SYSTEM32,
                );
                if self.dll.is_null() {
                    return None;
                }
            }
            macro_rules! api {
                ($n:literal,$ty:ty) => {
                    std::mem::transmute::<unsafe extern "system" fn() -> isize, $ty>(
                        GetProcAddress(self.dll, concat!($n, "\0").as_ptr())?,
                    )
                };
            }
            if self.sensor == 0 {
                let init = api!("zesInit", unsafe extern "system" fn(u32) -> i32);
                if init(0) != 0 {
                    return None;
                }
                let drivers = api!(
                    "zesDriverGet",
                    unsafe extern "system" fn(*mut u32, *mut usize) -> i32
                );
                type Items = unsafe extern "system" fn(usize, *mut u32, *mut usize) -> i32;
                let devices = api!("zesDeviceGet", Items);
                let sensors = api!("zesDeviceEnumTemperatureSensors", Items);
                let props = api!(
                    "zesTemperatureGetProperties",
                    unsafe extern "system" fn(usize, *mut u64) -> i32
                );
                let mut d = [0; 16];
                let mut n = 16;
                if drivers(&mut n, d.as_mut_ptr()) != 0 {
                    return None;
                }
                'outer: for driver in d.into_iter().take(n as usize) {
                    let mut list = [0; 16];
                    n = 16;
                    if devices(driver, &mut n, list.as_mut_ptr()) != 0 {
                        continue;
                    }
                    for device in list.into_iter().take(n as usize) {
                        let mut temps = [0; 32];
                        n = 32;
                        if sensors(device, &mut n, temps.as_mut_ptr()) != 0 {
                            continue;
                        }
                        for sensor in temps.into_iter().take(n as usize) {
                            let mut data = [0u64; 16];
                            data[0] = 0x14;
                            if props(sensor, data.as_mut_ptr()) == 0 && data[2] as u32 == 1 {
                                self.sensor = sensor;
                                break 'outer;
                            }
                        }
                    }
                }
            }
            let get = api!(
                "zesTemperatureGetState",
                unsafe extern "system" fn(usize, *mut f64) -> i32
            );
            let mut t = 0.;
            if self.sensor != 0 && get(self.sensor, &mut t) == 0 && t > 0. && t < 150. {
                self.skip = 0;
                return Some(t.round() as i32);
            }
            self.sensor = 0;
            None
        }
    }
}
