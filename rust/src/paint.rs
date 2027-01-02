use std::{collections::HashMap, ptr::null_mut};
use windows::{
    Win32::{
        Foundation::SIZE,
        Graphics::{
            Direct2D::{Common::*, *},
            DirectWrite::*,
            Dxgi::Common::DXGI_FORMAT_B8G8R8A8_UNORM,
            Gdi::HDC as Dc,
        },
        UI::Shell::*,
    },
    core::{HSTRING, Result, w},
};
use windows_sys::Win32::{Foundation::*, Graphics::Gdi::*, UI::WindowsAndMessaging::*};

#[derive(Clone, Copy, Debug, Default)]
pub struct R(pub f32, pub f32, pub f32, pub f32);
impl R {
    pub fn hit(self, x: f32, y: f32) -> bool {
        x >= self.0 && x < self.0 + self.2 && y >= self.1 && y < self.1 + self.3
    }
    pub fn inset(self, g: f32) -> Self {
        Self(self.0 + g, self.1 + g, self.2 - 2. * g, self.3 - 2. * g)
    }
    fn rect(self) -> D2D_RECT_F {
        D2D_RECT_F {
            left: self.0,
            top: self.1,
            right: self.0 + self.2,
            bottom: self.1 + self.3,
        }
    }
}
pub const WHITE: u32 = 0xfff6f8ff;
pub const MUTED: u32 = 0xffbccada;
pub const BLUE: u32 = 0xff99d5ff;

pub const HOVER: u32 = 0x28ffffff;
pub const CARD: u32 = 0xff303744;
fn color(c: u32) -> D2D1_COLOR_F {
    D2D1_COLOR_F {
        r: ((c >> 16) & 255) as f32 / 255.,
        g: ((c >> 8) & 255) as f32 / 255.,
        b: (c & 255) as f32 / 255.,
        a: (c >> 24) as f32 / 255.,
    }
}
fn format() -> D2D1_PIXEL_FORMAT {
    D2D1_PIXEL_FORMAT {
        format: DXGI_FORMAT_B8G8R8A8_UNORM,
        alphaMode: D2D1_ALPHA_MODE_PREMULTIPLIED,
    }
}
pub struct Pixels {
    pub w: u32,
    pub h: u32,
    pub data: Vec<u8>,
}
pub fn icon(path: &str, edge: i32) -> Option<Pixels> {
    unsafe {
        let target = if path.eq_ignore_ascii_case("explorer.exe") {
            String::from(r"C:\Windows\explorer.exe")
        } else {
            path.to_owned()
        };
        let factory: IShellItemImageFactory =
            SHCreateItemFromParsingName(&HSTRING::from(target), None).ok()?;
        let bmp = factory
            .GetImage(
                SIZE { cx: edge, cy: edge },
                SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK,
            )
            .ok()?
            .0;
        let mut b = BITMAP::default();
        GetObjectW(
            bmp,
            size_of::<BITMAP>() as _,
            (&mut b as *mut BITMAP).cast(),
        );
        let (w, h) = (b.bmWidth, b.bmHeight.abs());
        let mut info = bmi(w, h);
        let dc = CreateCompatibleDC(null_mut());
        let mut data = vec![0u8; (w * h * 4) as usize];
        let ok = GetDIBits(
            dc,
            bmp,
            0,
            h as _,
            data.as_mut_ptr().cast(),
            &mut info,
            DIB_RGB_COLORS,
        );
        DeleteDC(dc);
        DeleteObject(bmp);
        (ok != 0).then_some(Pixels {
            w: w as _,
            h: h as _,
            data,
        })
    }
}
fn bmi(w: i32, h: i32) -> BITMAPINFO {
    let mut b = BITMAPINFO::default();
    b.bmiHeader = BITMAPINFOHEADER {
        biSize: size_of::<BITMAPINFOHEADER>() as _,
        biWidth: w,
        biHeight: -h,
        biPlanes: 1,
        biBitCount: 32,
        biCompression: BI_RGB,
        ..Default::default()
    };
    b
}
pub struct Canvas {
    dc: HDC,
    old: HGDIOBJ,
    bmp: HBITMAP,
    bits: *mut u8,
    target: ID2D1DCRenderTarget,
    glass: ID2D1LinearGradientBrush,
    brush: ID2D1SolidColorBrush,
    write: IDWriteFactory,
    fonts: HashMap<(i32, bool, bool), IDWriteTextFormat>,
    images: HashMap<String, ID2D1Bitmap>,
    pub size: SIZE2,
    pub dpi: f32,
}
pub type SIZE2 = (i32, i32);
impl Drop for Canvas {
    fn drop(&mut self) {
        unsafe {
            SelectObject(self.dc, self.old);
            DeleteObject(self.bmp);
            DeleteDC(self.dc);
        }
    }
}
impl Canvas {
    pub fn new(width: i32, height: i32, dpi: f32) -> Result<Self> {
        unsafe {
            let factory: ID2D1Factory = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, None)?;
            let target = factory.CreateDCRenderTarget(&D2D1_RENDER_TARGET_PROPERTIES {
                r#type: D2D1_RENDER_TARGET_TYPE_SOFTWARE,
                pixelFormat: format(),
                dpiX: dpi * 96.,
                dpiY: dpi * 96.,
                ..Default::default()
            })?;
            let write: IDWriteFactory = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED)?;
            let brush = target.CreateSolidColorBrush(&color(WHITE), None)?;
            let stops = target.CreateGradientStopCollection(
                &[(0., 0xd4566479), (0.16, 0xcc343e4f), (1., 0xd21d2431)].map(|(position, c)| {
                    D2D1_GRADIENT_STOP {
                        position,
                        color: color(c),
                    }
                }),
                D2D1_GAMMA_2_2,
                D2D1_EXTEND_MODE_CLAMP,
            )?;
            let glass = target.CreateLinearGradientBrush(
                &D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES {
                    startPoint: Default::default(),
                    endPoint: windows_numerics::Vector2 { X: 0., Y: 1. },
                },
                None,
                &stops,
            )?;
            let dc = CreateCompatibleDC(null_mut());
            let mut bits = null_mut();
            let bmp = CreateDIBSection(
                dc,
                &bmi(width, height),
                DIB_RGB_COLORS,
                &mut bits,
                null_mut(),
                0,
            );
            if bmp.is_null() {
                DeleteDC(dc);
                return Err(windows::core::Error::from_thread());
            }
            let old = SelectObject(dc, bmp);
            let c = Self {
                dc,
                old,
                bmp,
                bits: bits.cast(),
                target,
                glass,
                brush,
                write,
                fonts: HashMap::new(),
                images: HashMap::new(),
                size: (width, height),
                dpi,
            };
            c.target.BindDC(
                Dc(dc),
                &windows::Win32::Foundation::RECT {
                    left: 0,
                    top: 0,
                    right: width,
                    bottom: height,
                },
            )?;
            c.target
                .SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            Ok(c)
        }
    }
    pub fn start(&self) {
        unsafe {
            self.target.BeginDraw();
            self.target.Clear(None)
        }
    }
    pub fn finish(&self, hwnd: HWND, x: i32, y: i32) -> Result<()> {
        unsafe {
            self.target.EndDraw(None, None)?;
            let size = windows_sys::Win32::Foundation::SIZE {
                cx: self.size.0,
                cy: self.size.1,
            };
            let blend = BLENDFUNCTION {
                BlendOp: 0,
                BlendFlags: 0,
                SourceConstantAlpha: 255,
                AlphaFormat: 1,
            };
            if UpdateLayeredWindow(
                hwnd,
                null_mut(),
                &POINT { x, y },
                &size,
                self.dc,
                &POINT::default(),
                0,
                &blend,
                ULW_ALPHA,
            ) == 0
            {
                return Err(windows::core::Error::from_thread());
            }
            Ok(())
        }
    }
    pub fn snapshot(&self, path: &str) {
        let (w, h) = self.size;
        let mut bytes = Vec::new();
        bytes.extend(w.to_le_bytes());
        bytes.extend(h.to_le_bytes());
        bytes.extend_from_slice(unsafe {
            std::slice::from_raw_parts(self.bits, (w * h * 4) as usize)
        });
        let _ = std::fs::write(path, bytes);
    }
    pub fn round(&self, r: R, radius: f32, c: u32) {
        unsafe {
            let rect = D2D1_ROUNDED_RECT {
                rect: r.rect(),
                radiusX: radius,
                radiusY: radius,
            };
            self.brush.SetColor(&color(c));
            self.target.FillRoundedRectangle(&rect, &self.brush);
        }
    }
    pub fn glass(&self, r: R, radius: f32) {
        unsafe {
            let pixel = 1. / self.dpi;
            let outline = D2D1_ROUNDED_RECT {
                rect: r.inset(pixel / 2.).rect(),
                radiusX: radius - pixel / 2.,
                radiusY: radius - pixel / 2.,
            };
            self.glass
                .SetStartPoint(windows_numerics::Vector2 { X: 0., Y: r.1 });
            self.glass.SetEndPoint(windows_numerics::Vector2 {
                X: 0.,
                Y: r.1 + r.3,
            });
            self.target.FillRoundedRectangle(&outline, &self.glass);
            self.brush.SetColor(&color(0x62ffffff));
            self.target
                .DrawRoundedRectangle(&outline, &self.brush, pixel, None);
        }
    }
    pub fn text(&mut self, r: R, s: &str, size: f32, c: u32) {
        self.write(r, s, size, c, false, false)
    }
    pub fn symbol(&mut self, r: R, s: &str, size: f32, c: u32) {
        self.write(r, s, size, c, true, false)
    }
    pub fn left(&mut self, r: R, s: &str, size: f32, c: u32) {
        self.write(r, s, size, c, false, true)
    }
    fn write(&mut self, r: R, s: &str, size: f32, c: u32, symbol: bool, left: bool) {
        unsafe {
            let k = ((size * 4.).round() as i32, symbol, left);
            if !self.fonts.contains_key(&k) {
                let Ok(f) = self.write.CreateTextFormat(
                    if symbol {
                        w!("Segoe MDL2 Assets")
                    } else {
                        w!("Microsoft YaHei UI")
                    },
                    None,
                    DWRITE_FONT_WEIGHT_NORMAL,
                    DWRITE_FONT_STYLE_NORMAL,
                    DWRITE_FONT_STRETCH_NORMAL,
                    size,
                    w!("zh-CN"),
                ) else {
                    return;
                };
                let _ = f.SetTextAlignment(if left {
                    DWRITE_TEXT_ALIGNMENT_LEADING
                } else {
                    DWRITE_TEXT_ALIGNMENT_CENTER
                });
                let _ = f.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
                let _ = f.SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
                self.fonts.insert(k, f);
            }
            self.brush.SetColor(&color(c));
            self.target.DrawText(
                &s.encode_utf16().collect::<Vec<_>>(),
                &self.fonts[&k],
                &r.rect(),
                &self.brush,
                D2D1_DRAW_TEXT_OPTIONS_CLIP,
                DWRITE_MEASURING_MODE_NATURAL,
            );
        }
    }
    pub fn image(&mut self, r: R, key: &str, p: Option<&Pixels>) -> bool {
        unsafe {
            if !self.images.contains_key(key) {
                let Some(p) = p else { return false };
                if p.data.len() != p.w as usize * p.h as usize * 4 {
                    return false;
                }
                let Ok(b) = self.target.CreateBitmap(
                    D2D_SIZE_U {
                        width: p.w,
                        height: p.h,
                    },
                    Some(p.data.as_ptr().cast()),
                    p.w * 4,
                    &D2D1_BITMAP_PROPERTIES {
                        pixelFormat: format(),
                        dpiX: 96.,
                        dpiY: 96.,
                    },
                ) else {
                    return false;
                };
                self.images.insert(key.into(), b);
            }
            let b = &self.images[key];
            let size = b.GetSize();
            let side = r.2.min(r.3);
            let a = size.width.max(size.height);
            let w = side * size.width / a;
            let h = side * size.height / a;
            let dest = R(r.0 + (r.2 - w) / 2., r.1 + (r.3 - h) / 2., w, h);
            self.target.DrawBitmap(
                b,
                Some(&dest.rect()),
                1.,
                D2D1_BITMAP_INTERPOLATION_MODE_LINEAR,
                None,
            );
            true
        }
    }
}
