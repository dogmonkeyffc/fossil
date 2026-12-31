using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.IO;
partial class Bar {
    static string BrowserExecutable(){
                var id=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice","ProgId",null) as string;
                if(id!=null){
                    string cmd=Microsoft.Win32.Registry.GetValue(@"HKEY_CLASSES_ROOT\"+id+@"\shell\open\command","","") as string;
                    if(!String.IsNullOrWhiteSpace(cmd)){
                        int end=cmd.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
                        if(end>0){
                            var exe=Environment.ExpandEnvironmentVariables(cmd.Substring(0,end+4).TrimStart(' ','"'));
                            if(Path.IsPathRooted(exe)&&!exe.StartsWith(@"\\")&&File.Exists(exe))return exe;
                        }
                    }
                }
        return null;
    }
    static BitmapSource ShellArt(string target,bool pin){
        string path=null;
        if(pin&&target!="explorer.exe")path=target;
        else switch(target){
            case "explorer.exe":path=prefix+"Microsoft.Windows.Explorer";break;
            case "notepad.exe":path=prefix+"Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";break;
            case "calc.exe":path=prefix+"Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";break;
            case "powershell.exe":path=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");break;
            case "ms-settings:":path=prefix+"windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";break;
            case "shell:Downloads":case "shell:RecycleBinFolder":path=target;break;
            case "https://www.bing.com/":
                path=BrowserExecutable();                break;
        }
        if(path==null)return null;
        var image=IconFor(path,256) as BitmapSource;
        if(image==null||image.PixelWidth<48)return null;
        // Normalize the visible artwork, ignoring transparent shell padding.
        var bitmap=new FormatConvertedBitmap(image,PixelFormats.Pbgra32,null,0);
        int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
        var data=new byte[w*h*4];
        bitmap.CopyPixels(data,w*4,0);
        int x0=w,y0=h,x1=-1,y1=-1;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            if(data[4*(y*w+x)+3]<28)continue;
            x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
        }
        if(x1<x0||y1<y0)return null;
        var crop=new CroppedBitmap(bitmap,new Int32Rect(x0,y0,x1-x0+1,y1-y0+1));
        crop.Freeze();return crop;
    }

    static UIElement VectorIcon(string target){
        string path;
        switch(target){
            case "@start":
                // Broad outer corners, tighter corners around the central cross.
                path="M19,8 H27 A3,3 0 0 1 30,11 V27 A3,3 0 0 1 27,30 H11 A3,3 0 0 1 8,27 V19 A11,11 0 0 1 19,8 Z "+
                     "M37,8 H45 A11,11 0 0 1 56,19 V27 A3,3 0 0 1 53,30 H37 A3,3 0 0 1 34,27 V11 A3,3 0 0 1 37,8 Z "+
                     "M11,34 H27 A3,3 0 0 1 30,37 V53 A3,3 0 0 1 27,56 H19 A11,11 0 0 1 8,45 V37 A3,3 0 0 1 11,34 Z "+
                     "M37,34 H53 A3,3 0 0 1 56,37 V45 A11,11 0 0 1 45,56 H37 A3,3 0 0 1 34,53 V37 A3,3 0 0 1 37,34 Z";
                break;
            case "explorer.exe":path="M9,20Q9,15 14,15H26L32,21H50Q55,21 55,26V27H9Z M9,30H55V45Q55,50 50,50H14Q9,50 9,45Z";break;
            case "https://www.bing.com/":path="M32,11A21,21 0 1 1 31.99,11Z M32,11C18,19 18,45 32,53C46,45 46,19 32,11 M12,26H52 M12,38H52";break;
            case "notepad.exe":path="M15,16Q15,12 19,12H45Q49,12 49,16V40L37,52H19Q15,52 15,48Z M37,52V40H49 M23,23H41 M23,31H36";break;
            case "calc.exe":path="M16,15Q16,11 20,11H44Q48,11 48,15V49Q48,53 44,53H20Q16,53 16,49Z M23,19H41V26H23Z M24,34H25 M32,34H33 M40,34H41 M24,41H25 M32,41H33 M40,41V46 M24,47H33";break;
            case "powershell.exe":path="M10,18Q10,14 14,14H50Q54,14 54,18V46Q54,50 50,50H14Q10,50 10,46Z M19,24L27,32L19,40 M32,40H44";break;
            case "ms-settings:":path="M28,10H36L38,16L43,18L49,16L53,23L48,28V36L53,41L49,48L43,46L38,48L36,54H28L26,48L21,46L15,48L11,41L16,36V28L11,23L15,16L21,18L26,16Z M32,24A8,8 0 1 1 31.99,24Z";break;
            case "shell:Downloads":path="M32,11V41 M19,29L32,42L45,29 M13,43V48Q13,52 17,52H47Q51,52 51,48V43";break;
            case "shell:RecycleBinFolder":path="M12,18H52 M25,18V12H39V18 M17,19L20,48Q20,52 24,52H40Q44,52 44,48L47,19 M28,26V44 M36,26V44";break;
            default:return null;
        }
        bool solid=target=="@start"||target=="explorer.exe";
        return new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Fill=solid?Brushes.White:null,Stroke=solid?null:Brushes.White,
            StrokeThickness=3.1,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
    }
    double PixelScale(){
        var s=PresentationSource.FromVisual(this);
        return s==null?1:s.CompositionTarget.TransformToDevice.M11;
    }
    static void Export(BitmapSource frame,string fileName){
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(frame));
        using(var stream=File.Create(fileName))png.Save(stream);
    }
    void RenderBar(){
        double dpi=96*PixelScale();
        int w=(int)Math.Round(Width*dpi/96),h=(int)Math.Ceiling(Height*dpi/96);
        var frame=new RenderTargetBitmap(w,h,dpi,dpi,PixelFormats.Pbgra32);
        frame.Render(c);
        Export(frame,"Dock-preview.png");
        int side=Math.Max(1,(int)Math.Floor((w-(items.Count+2.5)*u*dpi/96)/2));
        int strip=Math.Min(h,(int)Math.Round(tray.Height*dpi/96));
        Export(new CroppedBitmap(frame,new Int32Rect(w-side,h-strip,side,strip)),"Dock-right.png");
        Export(new CroppedBitmap(frame,new Int32Rect(0,h-strip,side,strip)),"Dock-left.png");
        int span=Math.Min(w,(int)Math.Ceiling((items.Count+2.5)*u*dpi/96));
        Export(new CroppedBitmap(frame,new Int32Rect((w-span)/2,0,span,h)),"Dock-detail.png");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AcrylicPolicy { public int state, flags; public uint color; public int animation; }
    [StructLayout(LayoutKind.Sequential)]
    struct CompositionData { public int attribute; public IntPtr data; public int size; }
    [DllImport("user32.dll")]
    static extern bool SetWindowCompositionAttribute(IntPtr window,ref CompositionData data);
    static bool EnableAcrylic(IntPtr hwnd){
        var policy=new AcrylicPolicy{state=4,flags=2,color=0x7135251E};
        int size=Marshal.SizeOf(policy);
        var buffer=Marshal.AllocHGlobal(size);
        try{
            Marshal.StructureToPtr(policy,buffer,false);
            var attr=new CompositionData{attribute=19,data=buffer,size=size};
            return SetWindowCompositionAttribute(hwnd,ref attr);
        }catch(EntryPointNotFoundException){return false;}
        finally{Marshal.FreeHGlobal(buffer);}
    }
    static Brush Frost(double dpi,bool light=false){
        var drawing=new DrawingGroup();
        var wash=new LinearGradientBrush();
        wash.StartPoint=new Point(0,0);wash.EndPoint=new Point(0,1);
        wash.GradientStops.Add(new GradientStop(Col(light?"F3F2F0FF":"CB526074"),0));
        wash.GradientStops.Add(new GradientStop(Col(light?"EDE6E4F6":"C5313847"),.16));
        wash.GradientStops.Add(new GradientStop(Col(light?"E6DCD8F0":"CF202634"),1));
        const int n=128;
        var bytes=new byte[n*n*4];var rng=new Random(23);
        for(int i=0;i<bytes.Length;i+=4){
            byte a=(byte)rng.Next(12);
            bytes[i+3]=a;
            if(rng.Next(2)==1)bytes[i]=bytes[i+1]=bytes[i+2]=a;
        }
        var speckle=BitmapSource.Create(n,n,96,96,PixelFormats.Pbgra32,null,bytes,n*4);
        var noise=new ImageBrush(speckle){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,n/dpi,n/dpi)};
        using(var ctx=drawing.Open()){
            var area=new Rect(0,0,2048,80);
            ctx.DrawRectangle(wash,null,area);ctx.DrawRectangle(noise,null,area);
        }
        var finish=new DrawingBrush(drawing);finish.Freeze();return finish;
    }

}

