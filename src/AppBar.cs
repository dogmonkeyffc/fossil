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
    IntPtr hiddenTaskbar;
    [DllImport("wtsapi32.dll")]
    static extern bool WTSRegisterSessionNotification(IntPtr hwnd,uint flags);
    [DllImport("wtsapi32.dll")]
    static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    readonly System.Windows.Threading.DispatcherTimer unlockTimer=new System.Windows.Threading.DispatcherTimer();
    bool verifyUnlock;

    void RestoreLayoutAfterUnlock(object sender,EventArgs e){
        unlockTimer.Stop();
        if(closed)return;
        // Explorer can restore the original taskbar and work area independently.
        if(topInset>0&&hiddenTaskbar==FindWindow("Shell_TrayWnd",null)&&IsWindowVisible(hiddenTaskbar))
            ShowWindow(hiddenTaskbar,0);
        allocated=new Box();
        Place();
        if(!verifyUnlock){
            verifyUnlock=true;
            unlockTimer.Interval=TimeSpan.FromMilliseconds(1600);
            unlockTimer.Start();
        }else if(registered){
            FitStartupWindows(ReadWindows(),true);
        }
    }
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
        hiddenTaskbar=hwnd;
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
        bool listening=WTSRegisterSessionNotification(bar.hwnd,0);
        unlockTimer.Tick+=RestoreLayoutAfterUnlock;
        Closing+=(s,e)=>{
            closed=true;
            unlockTimer.Stop();
            if(listening)WTSUnRegisterSessionNotification(bar.hwnd);
            if(registered) SHAppBarMessage(RemoveBar,ref bar);
            source.RemoveHook(Receive);
        };
        HideTaskbar();
        Place();
        // Let Explorer finish negotiating both edges before adjusting existing windows.
        var startup=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1600)};
        var maximized=new System.Collections.Generic.List<AppWindow>();
        bool verify=false;
        startup.Tick+=(s,e)=>{
            startup.Stop();
            if(closed||!registered)return;
            FitStartupWindows(maximized,verify);
            // Some maximized apps initially move without accepting the new height.
            if(!verify&&maximized.Count>0){
                verify=true;
                startup.Interval=TimeSpan.FromMilliseconds(400);
                startup.Start();
            }
        };
        startup.Start();
    }

    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]
    static extern int ReadFrame(IntPtr hwnd,int attribute,out Box bounds,int size);

    void FitStartupWindows(System.Collections.Generic.List<AppWindow> maximized,bool verify){
        var monitor=MonitorFromWindow(bar.hwnd,0);
        var area=new Box();
        if(monitor==IntPtr.Zero||!SystemParametersInfo(48,0,ref area,0))return;
        area.bottom=Math.Min(area.bottom,allocated.top);
        if(area.bottom<=area.top)return;
        foreach(var window in verify?maximized:ReadWindows()){
            var h=window.handle;
            if(MonitorFromWindow(h,0)!=monitor||IsIconic(h)||!window.Current())continue;
            if(verify&&!IsZoomed(h))continue;
            if(!verify&&IsZoomed(h))maximized.Add(window);
            FitWindow(h,area);
        }
    }
    static void FitWindow(IntPtr h,Box area){
        const int resizeFrame=0x40000,caption=0xc00000;
        int style=GetWindowLong(h,-16);
        if((style&resizeFrame)==0||(style&caption)!=caption)return;
        Box rect,frame;
        if(!GetWindowRect(h,out rect))return;
        if(ReadFrame(h,9,out frame,Marshal.SizeOf(typeof(Box)))!=0)frame=rect;
        if(frame.top<=0&&frame.bottom>=GetSystemMetrics(1)&&frame.left<=0&&frame.right>=GetSystemMetrics(0))return;
        int top,bottom;
        if(IsZoomed(h)){
            // Maximized windows extend past the work area by an invisible resize border.
            int border=Math.Max(0,(rect.right-rect.left-(area.right-area.left))/2);
            top=area.top-border;
            bottom=area.bottom+border;
        }else{
            // Preserve horizontal placement and avoid changing windows spanning monitors.
            if(frame.left<0||frame.right>GetSystemMetrics(0))return;
            int height=Math.Min(frame.bottom-frame.top,area.bottom-area.top);
            int y=Math.Max(area.top,Math.Min(frame.top,area.bottom-height));
            top=y+(rect.top-frame.top);
            bottom=y+height+(rect.bottom-frame.bottom);
        }
        if(bottom<=top||(top==rect.top&&bottom==rect.bottom))return;
        const uint noZOrder=4,noActivate=16,asyncPosition=0x4000;
        SetWindowPos(h,IntPtr.Zero,rect.left,top,rect.right-rect.left,bottom-top,noZOrder|noActivate|asyncPosition);
    }

    IntPtr Receive(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(closed)return IntPtr.Zero;
        const int sessionChange=0x02B1,sessionLock=7,sessionUnlock=8;
        if(msg==sessionChange){
            if(wp.ToInt32()==sessionLock)unlockTimer.Stop();
            if(wp.ToInt32()==sessionUnlock){
                unlockTimer.Stop();
                verifyUnlock=false;
                unlockTimer.Interval=TimeSpan.FromMilliseconds(250);
                unlockTimer.Start();
            }
        }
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















