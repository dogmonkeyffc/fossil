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
    class Mark {
        public string key;
        public Border dot=new Border{Height=3,Width=3,CornerRadius=new CornerRadius(2),IsHitTestVisible=false,Visibility=Visibility.Hidden,RenderTransform=new TranslateTransform()};
    }
    readonly Dictionary<Button,Mark> marks=new Dictionary<Button,Mark>();
    void AddMark(Button button,string target){
        string key=null;
        switch(target){
            case terminalApp:key="WindowsTerminal";break;
            case chatApp:key="ChatGPT";break;
            case "calc.exe":key="CalculatorApp";break;
            case "ms-settings:":key="SystemSettings";break;
            case "https://www.bing.com/":
                try{var path=BrowserExecutable();if(path!=null)key=Path.GetFileNameWithoutExtension(path);}catch{}
                break;
            default:if(target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))key=Path.GetFileNameWithoutExtension(target);break;
        }
        var mark=new Mark{key=key};
        marks.Add(button,mark);
        Canvas.SetBottom(mark.dot,2);
        c.Children.Add(mark.dot);
    }
    void RefreshMarks(){
        var open=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names=new Dictionary<int,string>();
        string front=null;
        var active=GetForegroundWindow();
        EnumWindows((hwnd,state)=>{
            int cloaked,pid;
            if(!IsWindowVisible(hwnd)||(GetWindowLong(hwnd,-20)&128)!=0)return true;
            if(DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0&&cloaked!=0)return true;
            GetWindowThreadProcessId(hwnd,out pid);
            string key;
            if(!names.TryGetValue(pid,out key)){
                try{using(var process=Process.GetProcessById(pid))key=process.ProcessName;}catch{return true;}
                names[pid]=key;
            }
            if(key.Equals("explorer",StringComparison.OrdinalIgnoreCase)){
                var cls=new StringBuilder(80);GetClassName(hwnd,cls,80);
                if(cls.ToString()!="CabinetWClass")return true;
            }
            open.Add(key);
            if(hwnd==active)front=key;
            return true;
        },IntPtr.Zero);
        foreach(var m in marks.Values){
            bool focused=m.key!=null&&String.Equals(m.key,front,StringComparison.OrdinalIgnoreCase);
            m.dot.Visibility=m.key!=null&&open.Contains(m.key)?Visibility.Visible:Visibility.Hidden;
            double width=focused?14:3;
            if(m.dot.Width!=width||m.dot.Background==null){
                m.dot.Width=width;m.dot.Margin=new Thickness(-width/2,0,0,0);
                m.dot.Background=Ink(focused?"79C9FF":"D7DFED");
            }
        }
    }
    void StartMarks(){
        RefreshMarks();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(s,e)=>RefreshMarks();
        Closed+=(s,e)=>timer.Stop();timer.Start();
    }
}

