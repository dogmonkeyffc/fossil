using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

partial class Bar {
    sealed class AppIdentity {
        public string id,path;
        public bool Matches(AppIdentity window){
            if(!String.IsNullOrEmpty(id)&&!String.IsNullOrEmpty(window.id))
                return String.Equals(id,window.id,StringComparison.OrdinalIgnoreCase);
            return !String.IsNullOrEmpty(path)&&String.Equals(path,window.path,StringComparison.OrdinalIgnoreCase);
        }
        public static AppIdentity FromTarget(string target){
            var app=new AppIdentity();
            if(target.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){
                app.id=target.Substring(prefix.Length);
                return app;
            }
            if(target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
                try{
                    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    dynamic item=shell.NameSpace(Path.GetDirectoryName(target)).ParseName(Path.GetFileName(target));
                    app.id=item.ExtendedProperty("System.AppUserModel.ID") as string;
                    dynamic link=item.GetLink;
                    // A document or profile shortcut must retain its launch arguments.
                    if(!String.IsNullOrWhiteSpace((string)link.Arguments))return app;
                    target=link.Path;
                }catch{return app;}
            }
            if(String.Equals(target,"explorer.exe",StringComparison.OrdinalIgnoreCase))
                target=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),target);
            if(!String.IsNullOrEmpty(target)&&target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&Path.IsPathRooted(target))
                app.path=target;
            return app;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid format; public uint index; }
    [StructLayout(LayoutKind.Explicit,Size=24)]
    struct PropertyValue {
        [FieldOffset(0)] public ushort type;
        [FieldOffset(8)] public IntPtr pointer;
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface WindowProperties {
        void GetCount(out uint count);
        void GetAt(uint index,out PropertyKey key);
        void GetValue(ref PropertyKey key,out PropertyValue value);
    }
    [DllImport("shell32.dll")]static extern int SHGetPropertyStoreForWindow(IntPtr hwnd,ref Guid iid,out WindowProperties store);
    [DllImport("ole32.dll")]static extern int PropVariantClear(ref PropertyValue value);
    static string WindowId(IntPtr hwnd){
        var iid=typeof(WindowProperties).GUID;
        WindowProperties store;
        if(SHGetPropertyStoreForWindow(hwnd,ref iid,out store)!=0||store==null)return null;
        try{
            var key=new PropertyKey{format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),index=5};
            PropertyValue value;
            store.GetValue(ref key,out value);
            try{return value.type==31?Marshal.PtrToStringUni(value.pointer):null;}
            finally{PropVariantClear(ref value);}
        }catch(COMException){return null;}
        finally{Marshal.ReleaseComObject(store);}
    }

    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]static extern int GetApplicationUserModelId(IntPtr process,ref uint size,StringBuilder id);
    static AppIdentity ProcessIdentity(int pid){
        var app=new AppIdentity();
        var handle=OpenProcess(0x1000,false,pid);
        if(handle==IntPtr.Zero)return app;
        try{
            var buffer=new StringBuilder(1024);
            int size=buffer.Capacity;
            if(QueryFullProcessImageName(handle,0,buffer,ref size))app.path=buffer.ToString();
            buffer.Clear();
            uint count=(uint)buffer.Capacity;
            if(GetApplicationUserModelId(handle,ref count,buffer)==0)app.id=buffer.ToString();
            return app;
        }finally{CloseHandle(handle);}
    }

    sealed class AppWindow {
        public IntPtr handle;
        public int pid;
        public string title;
        public AppIdentity app;
        public bool Current(){
            int owner;
            return GetWindowThreadProcessId(handle,out owner)!=0&&owner==pid&&TaskWindow(handle);
        }
    }
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll")]static extern IntPtr GetLastActivePopup(IntPtr hwnd);
    static bool TaskWindow(IntPtr hwnd){
        const int tool=0x80,noActivate=0x8000000,appWindow=0x40000;
        if(!IsWindowVisible(hwnd))return false;
        int style=GetWindowLong(hwnd,-20),cloaked;
        if((style&appWindow)==0&&((style&(tool|noActivate))!=0||GetWindow(hwnd,4)!=IntPtr.Zero))return false;
        return DwmGetWindowAttribute(hwnd,14,out cloaked,4)!=0||cloaked==0;
    }
    static List<AppWindow> ReadWindows(){
        var windows=new List<AppWindow>();
        var processes=new Dictionary<int,AppIdentity>();
        EnumWindows((hwnd,state)=>{
            if(!TaskWindow(hwnd))return true;
            int pid;
            GetWindowThreadProcessId(hwnd,out pid);
            AppIdentity process;
            if(!processes.TryGetValue(pid,out process))processes[pid]=process=ProcessIdentity(pid);
            if(String.Equals(Path.GetFileName(process.path),"explorer.exe",StringComparison.OrdinalIgnoreCase)){
                var cls=new StringBuilder(80);GetClassName(hwnd,cls,80);
                if(cls.ToString()!="CabinetWClass")return true;
            }
            var title=new StringBuilder(512);
            GetWindowText(hwnd,title,title.Capacity);
            var app=new AppIdentity{path=process.path,id=WindowId(hwnd)??process.id};
            windows.Add(new AppWindow{handle=hwnd,pid=pid,title=title.ToString(),app=app});
            return true;
        },IntPtr.Zero);
        return windows;
    }
}
