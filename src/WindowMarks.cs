using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Text;
partial class Bar {
    delegate bool VisitWindow(IntPtr handle,IntPtr state);
    [DllImport("user32.dll")]static extern bool EnumWindows(VisitWindow callback,IntPtr state);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int max);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr window,int attr,out int data,int bytes);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int max);

    class Mark {
        public AppIdentity app;
        public List<AppWindow> windows=new List<AppWindow>();
        public Border dot=new Border{Height=3,Width=3,CornerRadius=new CornerRadius(2),IsHitTestVisible=false,Visibility=Visibility.Hidden,RenderTransform=new TranslateTransform()};
    }
    readonly Dictionary<Button,Mark> marks=new Dictionary<Button,Mark>();
    void AddMark(Button button,string target){
        var mark=new Mark{app=AppIdentity.FromTarget(target)};
        marks.Add(button,mark);
        Canvas.SetBottom(mark.dot,2);
        c.Children.Add(mark.dot);
    }
    static bool IsFrontTask(AppWindow window,IntPtr active){
        return active!=IntPtr.Zero&&!IsIconic(window.handle)&&
            (window.handle==active||GetLastActivePopup(window.handle)==active);
    }
    // Keep the last external focus while the Dock receives a click.
    delegate void ForegroundEvent(IntPtr hook,uint kind,IntPtr window,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,ForegroundEvent callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    ForegroundEvent foregroundEvent;
    IntPtr taskForeground;
    IntPtr TaskForeground(){
        var current=GetForegroundWindow();
        if(current!=IntPtr.Zero&&(source==null||current!=source.Handle))taskForeground=current;
        return taskForeground;
    }
    void ToggleTask(AppWindow window,bool wasFocused){
        if(!window.Current())return;
        const int style=-16,minimizeBox=0x20000,minimize=6;
        if(wasFocused&&!IsIconic(window.handle)&&(GetWindowLong(window.handle,style)&minimizeBox)!=0){
            taskForeground=IntPtr.Zero;
            ShowWindowAsync(window.handle,minimize);
            return;
        }
        FocusTask(window);
    }
    static void FocusTask(AppWindow window){
        if(!window.Current())return;
        if(IsIconic(window.handle))ShowWindowAsync(window.handle,9);
        var popup=GetLastActivePopup(window.handle);
        SetForegroundWindow(IsWindowVisible(popup)?popup:window.handle);
    }
    void OpenItem(Button button,string target,string name){
        if(target=="@start"){ToggleLauncher();return;}
        var mark=marks[button];
        if(mark.app.path!=null||mark.app.id!=null){
            if(mark.windows.Count==0||mark.windows.Exists(w=>!w.Current()))RefreshMarks();
            if(mark.windows.Count==1){
                var window=mark.windows[0];
                ToggleTask(window,IsFrontTask(window,TaskForeground()));
                return;
            }
            if(mark.windows.Count>1){
                var menu=new ContextMenu{PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};
                foreach(var window in mark.windows){
                    var selected=window;
                    var option=new MenuItem{Header=new TextBlock{Text=String.IsNullOrEmpty(window.title)?name:window.title,
                        MaxWidth=480,TextTrimming=TextTrimming.CharacterEllipsis}};
                    option.Click+=(s,e)=>FocusTask(selected);
                    menu.Items.Add(option);
                }
                menu.IsOpen=true;
                return;
            }
            if(TryOpenTray(mark.app.path))return;
        }
        try{
            if(target.StartsWith("shell:"))Process.Start("explorer.exe","\""+target+"\"");
            else Process.Start(target);
        }catch(Exception ex){MessageBox.Show(ex.Message,name);}
    }
    void RefreshMarks(){
        var windows=ReadWindows();
        var active=TaskForeground();
        foreach(var m in marks.Values){
            m.windows=windows.FindAll(w=>m.app.Matches(w.app));
            bool focused=m.windows.Exists(w=>IsFrontTask(w,active));
            m.dot.Visibility=m.windows.Count>0?Visibility.Visible:Visibility.Hidden;
            double width=focused?14:3;
            if(m.dot.Width!=width||m.dot.Background==null){
                m.dot.Width=width;m.dot.Margin=new Thickness(-width/2,0,0,0);
                m.dot.Background=Ink(focused?"79C9FF":"D7DFED");
            }
        }
    }

    [DllImport("user32.dll")]static extern bool RegisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool DeregisterShellHookWindow(IntPtr hwnd);
    void StartMarks(){
        RefreshMarks();
        var hwnd=source.Handle;
        const uint EVENT_SYSTEM_FOREGROUND=3;
        foregroundEvent=(hook,kind,window,obj,child,thread,time)=>{
            if(window!=hwnd&&window==GetForegroundWindow())taskForeground=window;
        };
        var focusHook=SetWinEventHook(EVENT_SYSTEM_FOREGROUND,EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,foregroundEvent,0,0,0);
        var message=RegisterWindowMessage("SHELLHOOK");
        bool hooked=message!=0&&RegisterShellHookWindow(hwnd);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(hooked?5:1)};
        System.Windows.Interop.HwndSourceHook listener=delegate(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
            if(msg==message&&timer.Interval.TotalMilliseconds>100){
                timer.Stop();
                timer.Interval=TimeSpan.FromMilliseconds(80);
                timer.Start();
            }
            return IntPtr.Zero;
        };
        if(hooked)source.AddHook(listener);
        timer.Tick+=(s,e)=>{
            timer.Interval=TimeSpan.FromSeconds(hooked?5:1);
            RefreshMarks();
        };
        Closing+=(s,e)=>{
            timer.Stop();
            if(focusHook!=IntPtr.Zero)UnhookWinEvent(focusHook);
            if(hooked)source.RemoveHook(listener);
            if(hooked)DeregisterShellHookWindow(hwnd);
        };
        timer.Start();
    }
}
