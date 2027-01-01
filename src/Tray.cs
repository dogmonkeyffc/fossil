using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.IO;
using System.Threading;
using Microsoft.Win32;
using ShellUI;

partial class Bar {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    class TrayEntry {
        public string name,id;
        public IUIAutomationElement3 element;
        public BitmapSource icon;
    }
    static string KeyFor(string name){
        string s=name.Trim().ToLowerInvariant();
        string[] aliases={"英特尔® 驱动|dsatray","英特尔® graphics|intelgraphicssoftware","ollama|ollama app","微信|weixin","企业微信|wxwork","windows 安全中心|securityhealthsystray","任务管理器|taskmgr","流量监控器|trafficmonitor","windows 命令面板|microsoft.cmdpal.ui","蓝牙设备|explorer","powertoys awake|powertoys.awake","epic games|epicgameslauncher"};
        foreach(var pair in aliases){
            var parts=pair.Split('|');
            if(s.StartsWith(parts[0]))return parts[1];
        }
        return s.Split(' ','\r','\n','·')[0];
    }
    static Dictionary<string,BitmapSource> Snapshots(){
        var result=new Dictionary<string,BitmapSource>();
        using(var root=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings")){
            if(root==null)return result;
            var order=root.GetValue("UIOrderList") as byte[];
            if(order==null)return result;
            for(int i=order.Length-8;i>=0;i-=8){
                try{
                    using(var sub=root.OpenSubKey(BitConverter.ToUInt64(order,i).ToString())){
                        if(sub==null)continue;
                        var path=sub.GetValue("ExecutablePath") as string;
                        if(String.IsNullOrEmpty(path))continue;
                        var key=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                        var hint=sub.GetValue("InitialTooltip") as string;
                        if(result.ContainsKey(key)&&String.IsNullOrWhiteSpace(hint))continue;
                        var bytes=sub.GetValue("IconSnapshot") as byte[];
                        if(bytes==null||bytes.Length>262144)continue;
                        using(var stream=new MemoryStream(bytes)){
                            var bitmap=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                            bitmap.Freeze();result[key]=bitmap;
                            if(!String.IsNullOrWhiteSpace(hint))result[KeyFor(hint)]=bitmap;
                        }
                    }
                }catch{}
            }
        }
        return result;
    }
    static List<TrayEntry> ReadTray(){
        var apps=new List<TrayEntry>();
        var ui=(IUIAutomation)new CUIAutomation();
        var icons=Snapshots();
        foreach(string cls in new[]{"Shell_TrayWnd","TopLevelWindowForOverflowXamlIsland"}){
            var shell=FindWindow(cls,null);
            if(shell==IntPtr.Zero)continue;
            var h=FindWindowEx(shell,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
            if(h==IntPtr.Zero)h=shell;
            var list=ui.ElementFromHandle(h).FindAll(TreeScope.TreeScope_Descendants,ui.CreatePropertyCondition(30011,"NotifyItemIcon"));
            for(int i=0;i<list.Length;i++){
                try{
                    var el=(IUIAutomationElement3)list.GetElement(i);
                    var name=(el.CurrentName??"").Trim().Split('\n','\r')[0];
                    if(name.Length==0)continue;
                    BitmapSource image;
                    icons.TryGetValue(KeyFor(name),out image);
                    apps.Add(new TrayEntry{name=name,element=el,icon=image});
                }catch(COMException){}
            }
        }
        var counts=new Dictionary<string,int>();
        foreach(var app in apps){
            string key=KeyFor(app.name);
            int count;counts.TryGetValue(key,out count);
            app.id=key+"#"+count;counts[key]=count+1;
        }
        return apps;
    }
    readonly StackPanel inlineTray=new StackPanel{Orientation=Orientation.Horizontal};
    readonly string hiddenPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GrantDock.hidden-tray.txt");
    readonly HashSet<string> hiddenTray=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    bool preferencesLoaded;
    Border overflowButton;
    List<TrayEntry> trayEntries=new List<TrayEntry>();
    bool TryOpenTray(string path){
        if(String.IsNullOrEmpty(path))return false;
        var key=Path.GetFileNameWithoutExtension(path);
        // Explorer also owns unrelated tray items such as Bluetooth.
        if(String.Equals(key,"explorer",StringComparison.OrdinalIgnoreCase))return false;
        var matches=trayEntries.FindAll(item=>String.Equals(KeyFor(item.name),key,StringComparison.OrdinalIgnoreCase));
        if(matches.Count!=1)return false;
        // Tooltip aliases alone cannot distinguish installations with the same file name.
        var processes=System.Diagnostics.Process.GetProcessesByName(key);
        try{
            if(!Array.Exists(processes,p=>String.Equals(ProcessIdentity(p.Id).path,path,StringComparison.OrdinalIgnoreCase)))
                return false;
        }finally{foreach(var process in processes)process.Dispose();}
        RunTray(matches[0],false);
        return true;
    }
    void DrawInline(List<TrayEntry> apps){
        trayEntries=apps;
        if(!preferencesLoaded){
            preferencesLoaded=true;
            try{if(File.Exists(hiddenPath))hiddenTray.UnionWith(File.ReadAllLines(hiddenPath));}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        overflowButton.Visibility=apps.Exists(a=>hiddenTray.Contains(a.id))?Visibility.Visible:Visibility.Collapsed;
        inlineTray.Children.Clear();
        foreach(var app in apps){
            if(hiddenTray.Contains(app.id))continue;
            FrameworkElement face;
            if(app.icon!=null){
                double dpi=PixelScale();
                double edge=Math.Round(18*dpi);
                if(app.icon.PixelWidth>=15*dpi&&app.icon.PixelWidth<edge)edge=app.icon.PixelWidth;
                face=new Image{Source=app.icon,Width=edge/dpi,Height=edge/dpi,SnapsToDevicePixels=true};
                RenderOptions.SetBitmapScalingMode(face,BitmapScalingMode.HighQuality);
            }
            else{
                var letter=Caption(app.name.Substring(0,1),11);
                letter.Foreground=Brushes.White;letter.HorizontalAlignment=HorizontalAlignment.Center;
                face=new Border{Child=letter,Background=Grad("549CFE","2755B8"),CornerRadius=new CornerRadius(5),Width=17,Height=17};
            }
            face.Margin=new Thickness(0);
            var b=TileButton(face,app.name,()=>RunTray(app,false));
            b.Width=face.Width+12;b.Height=26;b.VerticalAlignment=VerticalAlignment.Center;
            b.MouseRightButtonUp+=(s,e)=>{e.Handled=true;RunTray(app,true);};
            inlineTray.Children.Add(b);
        }
    }
    void SaveTray(List<TrayEntry> apps){
        DrawInline(apps);
        try{File.WriteAllLines(hiddenPath,hiddenTray);}
        catch(Exception ex){MessageBox.Show(ex.Message,"无法保存托盘设置");}
    }
    int refreshingTray;
    void RefreshIcons(){
        if(Interlocked.Exchange(ref refreshingTray,1)!=0)return;
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                var apps=ReadTray();
                Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&!inlineTray.IsMouseOver)DrawInline(apps);}));
            }catch{}finally{Interlocked.Exchange(ref refreshingTray,0);}
        });
    }
    void RunTray(TrayEntry item,bool right){
        if(flyout!=null)flyout.Hide();
        RefreshIcons();
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                if(right)item.element.ShowContextMenu();
                else ((IUIAutomationInvokePattern)item.element.GetCurrentPattern(10000)).Invoke();
            }catch{
                Dispatcher.BeginInvoke(new Action(()=>MessageBox.Show("该应用未响应托盘操作，请重新打开托盘后再试。","Dock")));
            }
        });
    }
    static Border TrayAction(string text,Action click){
        var label=Caption(text,12);label.Foreground=Ink("D7E6FB");
        var b=TileButton(label,text,click);
        b.Padding=new Thickness(13,5,13,5);b.CornerRadius=new CornerRadius(15);
        b.Background=Ink("1FFFFFFF");
        b.MouseEnter+=(s,e)=>b.Background=Ink("36FFFFFF");
        b.MouseLeave+=(s,e)=>b.Background=Ink("1FFFFFFF");
        return b;
    }
    void FillTray(StackPanel host,List<TrayEntry> apps,bool edit=false,bool embedded=false){
        DrawInline(apps);
        var shown=edit?apps:apps.FindAll(a=>hiddenTray.Contains(a.id));
        if(!edit&&shown.Count==0){flyout.Hide();return;}
        host.Width=embedded?500:edit?420:Math.Max(220,20+80*Math.Min(5,shown.Count));
        host.Children.Clear();
        var header=new DockPanel{Margin=new Thickness(9,4,8,13)};
        var toggle=TrayAction(edit?"完成":"编辑",()=>FillTray(host,apps,!edit));
        DockPanel.SetDock(toggle,Dock.Right);if(!embedded)header.Children.Add(toggle);
        var title=Caption(embedded?"选择要在顶栏显示的图标":edit?"在 Dock 中显示":"收起的图标",16);
        title.FontWeight=FontWeights.SemiBold;title.Foreground=Brushes.White;
        header.Children.Add(title);host.Children.Add(header);
        if(apps.Count==0){var empty=Caption("暂无托盘图标",13);empty.Foreground=Brushes.White;host.Children.Add(empty);return;}
        var tiles=new WrapPanel{Width=host.Width-20,HorizontalAlignment=HorizontalAlignment.Center};
        foreach(var app in shown){
            var content=new StackPanel{Width=80,Height=76};
            var icon=new Grid{Width=44,Height=44,Margin=new Thickness(0,5,0,2)};
            if(app.icon!=null)icon.Children.Add(new Image{Source=app.icon,Width=29,Height=29});
            else{
                var letter=Caption(app.name.Substring(0,1),15);
                letter.Foreground=Brushes.White;letter.HorizontalAlignment=HorizontalAlignment.Center;
                icon.Children.Add(new Border{Child=letter,Background=Grad("549CFE","2755B8"),CornerRadius=new CornerRadius(9),Width=30,Height=30});
            }
            content.Children.Add(icon);
            string name=app.name.Split(' ','·')[0];
            switch(KeyFor(app.name)){
                case "microsoft.cmdpal.ui":name="命令面板";break;
                case "securityhealthsystray":name="安全中心";break;
                case "powertoys.awake":name="Awake";break;
                case "epicgameslauncher":name="Epic Games";break;
                case "dsatray":name="Intel 驱动";break;
                case "intelgraphicssoftware":name="Intel 显卡";break;
            }
            var label=Caption(name,11.5);
            label.Foreground=Ink("F0F4FC");label.TextTrimming=TextTrimming.CharacterEllipsis;
            label.TextAlignment=TextAlignment.Center;label.Margin=new Thickness(2,0,2,0);
            content.Children.Add(label);
            var mark=new Border{Width=17,Height=17,CornerRadius=new CornerRadius(9),BorderBrush=Ink("313744"),
                BorderThickness=new Thickness(1.5),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,0,-6,0)};
            Action update=()=>{
                bool on=!hiddenTray.Contains(app.id);
                mark.Background=Ink(on?"298BFF":"626D7F");
                mark.Child=on?Glyph("\uE73E",10):null;
                if(on)((TextBlock)mark.Child).Foreground=Brushes.White;
                content.Opacity=edit&&!on?.62:1;
            };
            if(edit){icon.Children.Add(mark);update();}
            var button=TileButton(content,app.name,()=>{
                if(!edit){RunTray(app,false);return;}
                if(!hiddenTray.Remove(app.id))hiddenTray.Add(app.id);
                SaveTray(apps);update();
            });
            button.MouseEnter+=(s,e)=>button.Background=Ink("19FFFFFF");
            button.MouseRightButtonUp+=(s,e)=>{e.Handled=true;if(!edit)RunTray(app,true);};
            tiles.Children.Add(button);
        }
        host.Children.Add(new ScrollViewer{Content=tiles,MaxHeight=embedded?300:Math.Min(380,SystemParameters.WorkArea.Height*.65),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(edit){
            var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,8,3)};
            footer.Children.Add(TrayAction("全部收起",()=>{foreach(var a in apps)hiddenTray.Add(a.id);SaveTray(apps);FillTray(host,apps,true,embedded);}));
            var all=TrayAction("全部显示",()=>{hiddenTray.Clear();SaveTray(apps);FillTray(host,apps,true,embedded);});
            all.Margin=new Thickness(8,0,0,0);footer.Children.Add(all);host.Children.Add(footer);
        }
    }

    void TrayPanel(StackPanel host,bool manage,bool embedded=false){
        var loading=Caption("正在读取托盘…",14);loading.Foreground=Brushes.White;host.Children.Add(loading);
        ThreadPool.QueueUserWorkItem(delegate{
            var list=new List<TrayEntry>();
            try{list=ReadTray();}catch{}
            Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&(embedded?host.IsLoaded:host==panelBody))FillTray(host,list,manage,embedded);}));
        });
    }
}








