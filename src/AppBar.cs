using System;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;

partial class Bar {
    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData {
        public int size;
        public IntPtr hwnd;
        public uint callback, edge;
        public Box bounds;
        public IntPtr param;
    }
    [DllImport("shell32.dll")]
    static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    const uint NewBar=0, RemoveBar=1, QueryPos=2, SetPos=3, BottomEdge=3;
    readonly uint callback=RegisterWindowMessage("GrantDock.AppBar");
    readonly uint shellRestart=RegisterWindowMessage("TaskbarCreated");
    AppBarData bar;
    HwndSource source;
    bool registered, pending, placing, closed;
    double? anchor;

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Box rect);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint value,ref Box rect,uint flags);
    static void SetTop(int from,int to){
        Box area=new Box();
        if(SystemParametersInfo(48,0,ref area,0)&&area.top==from&&area.bottom>to){
            area.top=to;
            SystemParametersInfo(47,0,ref area,to<from?0u:2u);
        }
    }
    static void RestoreTop(IntPtr hwnd,int height){
        if(hwnd!=FindWindow("Shell_TrayWnd",null))return;
        if(!IsWindowVisible(hwnd))ShowWindow(hwnd,8);
        SetTop((int)Math.Round(HeaderHeight()*GetSystemMetrics(0)/SystemParameters.PrimaryScreenWidth),height);
    }
    static void WatchTaskbar(string id){
        var args=id.Split(',');
        if(args.Length!=3)return;
        int pid,height;long h;
        if(!int.TryParse(args[0],out pid)||!long.TryParse(args[1],out h)||!int.TryParse(args[2],out height))return;
        try{
            using(var parent=System.Diagnostics.Process.GetProcessById(pid)){
                if(parent.ProcessName!=System.Diagnostics.Process.GetCurrentProcess().ProcessName)return;
                parent.WaitForExit();
            }
        }catch(ArgumentException){return;}
        var hwnd=new IntPtr(h);
        if(!IsWindowVisible(hwnd))RestoreTop(hwnd,height);
    }
    int topInset;
    Box allocated;
    void HideTaskbar(){
        IntPtr hwnd=FindWindow("Shell_TrayWnd",null);
        Box bounds,area=new Box();
        if(!IsWindowVisible(hwnd)||!GetWindowRect(hwnd,out bounds)||bounds.top!=0||bounds.bottom<=0||
            bounds.right-bounds.left<bounds.bottom||!SystemParametersInfo(48,0,ref area,0)||area.top!=bounds.bottom)return;
        try{
            var self=System.Diagnostics.Process.GetCurrentProcess();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(self.MainModule.FileName,"--restore "+self.Id+","+hwnd.ToInt64()+","+area.top){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden});
        }catch{return;}
        topInset=area.top;
        Closing+=(s,e)=>RestoreTop(hwnd,topInset);
        ShowWindow(hwnd,0);
    }

    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)]
    static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    static void ExcludeFromSwitcher(Window window){
        window.SourceInitialized+=(s,e)=>{
            const int exStyle=-20,toolWindow=0x80,appWindow=0x40000;
            var hwnd=new WindowInteropHelper(window).Handle;
            int current=GetWindowLong(hwnd,exStyle);
            SetWindowLong(hwnd,exStyle,(current|toolWindow)&~appWindow);
        };
    }
    void Attach(){
        source=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        source.AddHook(Receive);
        bar.size=Marshal.SizeOf(typeof(AppBarData));
        bar.hwnd=source.Handle;
        bar.callback=callback;
        bar.edge=BottomEdge;
        Closing+=(s,e)=>{
            closed=true;
            if(registered) SHAppBarMessage(RemoveBar,ref bar);
            source.RemoveHook(Receive);
        };
        HideTaskbar();
        Place();
    }

    IntPtr Receive(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(closed)return IntPtr.Zero;
        if(msg==shellRestart){registered=false;allocated=new Box();topInset=0;}
        if(msg==callback && wp.ToInt32()==2) {
            // ABN_FULLSCREENAPP
            bool full=lp!=IntPtr.Zero;
            Dispatcher.BeginInvoke(new Action(()=>{if(!closed){Topmost=!full;Opacity=full?0:1;if(statusWindow!=null){statusWindow.Topmost=!full;statusWindow.Opacity=Opacity;}}}));
        }
        if(msg==shellRestart || msg==0x7e || msg==0x2e0 ||
           (msg==callback && wp.ToInt32()==1 && !placing)){
            if(!pending){
                pending=true;
                Dispatcher.BeginInvoke(new Action(()=>{pending=false;if(!closed)Place();}));
            }
        }
        return IntPtr.Zero;
    }

    void Place(){
        if(!registered)registered=SHAppBarMessage(NewBar,ref bar)!=UIntPtr.Zero;
        if(!registered){anchor=null;Fit();return;}
        placing=true;
        try{
            double scale=source.CompositionTarget.TransformToDevice.M22;
            int height=(int)Math.Ceiling((1.1*UnitSize()+16)*scale);
            int bottom=GetSystemMetrics(1);
            bar.bounds=new Box{right=GetSystemMetrics(0),top=bottom-height,bottom=bottom};
            SHAppBarMessage(QueryPos,ref bar);
            bar.bounds.top=bar.bounds.bottom-height;
            if(!allocated.Equals(bar.bounds)){
                SHAppBarMessage(SetPos,ref bar);
                allocated=bar.bounds;
                if(topInset>0){
                    int compact=(int)Math.Round(HeaderHeight()*scale);
                    SetTop(topInset,compact);
                    var settle=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1400)};
                    settle.Tick+=(s,e)=>{
                        settle.Stop();
                        if(!closed&&topInset>0&&!IsWindowVisible(FindWindow("Shell_TrayWnd",null))){SetTop(topInset,compact);Fit();}
                    };
                    settle.Start();
                }
            }
            // Anchor to the allocated strip, never subtract our height twice.

            anchor=bar.bounds.bottom/scale;
            Fit();
        }finally{placing=false;}
    }
}















