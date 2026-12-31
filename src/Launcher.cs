using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Threading;
using System.IO;

partial class Bar {
    Window launcher;
    TextBox search;


    WrapPanel grid;
    ScrollViewer scroll;

    Action firstMatch;
    class Entry {public string name,path,group,letter,exe;public string[] keys=new string[0];public ImageSource image;}
    List<Entry> catalog=new List<Entry>();
    const string prefix=@"shell:AppsFolder\";
    [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Factory {void GetImage(System.Drawing.Size size,int flags,out IntPtr bitmap);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string name,IntPtr ctx,ref Guid id,[MarshalAs(UnmanagedType.Interface)]out Factory factory);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
    static ImageSource IconFor(string path,int pixels=128){
        IntPtr handle=IntPtr.Zero;
        Factory f=null;
        try{
            Guid id=typeof(Factory).GUID;
            SHCreateItemFromParsingName(path,IntPtr.Zero,ref id,out f);
            f.GetImage(new System.Drawing.Size(pixels,pixels),4,out handle);
            var image=Imaging.CreateBitmapSourceFromHBitmap(handle,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();return image;
        }catch{return null;}
        finally{if(handle!=IntPtr.Zero)DeleteObject(handle);if(f!=null)Marshal.ReleaseComObject(f);}
    }
    [DllImport("icu.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern IntPtr utrans_openU(string id,int length,int direction,IntPtr rules,int rulesLength,IntPtr parseError,ref int status);
    [DllImport("icu.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern void utrans_transUChars(IntPtr trans,[In,Out] System.Text.StringBuilder text,ref int length,int capacity,int start,ref int limit,ref int status);
    [DllImport("icu.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern void utrans_close(IntPtr trans);

    static string Compact(string text){
        var key=new System.Text.StringBuilder();
        foreach(char ch in text)if(char.IsLetterOrDigit(ch))key.Append(char.ToLowerInvariant(ch));
        return key.ToString();
    }
    static void IndexNames(List<Entry> apps){
        IntPtr trans=IntPtr.Zero;
        try{
            int status=0;
            try{trans=utrans_openU("Han-Latin; Latin-ASCII; Lower",-1,0,IntPtr.Zero,0,IntPtr.Zero,ref status);}
            catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
            foreach(var app in apps){
                var keys=new List<string>();
                keys.Add(Compact(app.name));
                if(app.path.Equals(terminalApp,StringComparison.OrdinalIgnoreCase)||app.name=="终端")
                    keys.AddRange(new[]{"zhongduan","zd","terminal","windowsterminal","wt","wtexe"});
                if(trans!=IntPtr.Zero&&System.Text.RegularExpressions.Regex.IsMatch(app.name,@"[\u3400-\u9fff]")){
                    int n=app.name.Length,end=n;
                    var text=new System.Text.StringBuilder(app.name,n*12+64);
                    status=0;
                    utrans_transUChars(trans,text,ref n,text.Capacity,0,ref end,ref status);
                    if(status<=0){
                        keys.Add(Compact(text.ToString()));
                        var initials=new System.Text.StringBuilder();
                        foreach(var part in text.ToString().Split(' '))if(part.Length>0)initials.Append(part[0]);
                        keys.Add(Compact(initials.ToString()));
                    }
                }
                app.keys=keys.ToArray();
            }
        }finally{if(trans!=IntPtr.Zero)utrans_close(trans);}
    }
    static int Rank(Entry app,string query,string key){
        int best=app.name.Equals(query,StringComparison.OrdinalIgnoreCase)?0:
            app.name.StartsWith(query,StringComparison.OrdinalIgnoreCase)?2:
            app.name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0?4:99;
        if(key.Length>0)foreach(var alias in app.keys){
            int pos=alias.IndexOf(key,StringComparison.Ordinal);
            if(pos>=0)best=Math.Min(best,pos==0?(alias.Length==key.Length?1:3):5);
        }
        return best;
    }
    IEnumerable<Entry> Results(string q){
        if(q.Length==0)return catalog;
        var key=Compact(q);
        return catalog.Select(app=>new {app,rank=Rank(app,q,key)})
            .Where(hit=>hit.rank<99).OrderBy(hit=>hit.rank).Select(hit=>hit.app);
    }

    void LoadApps(){
        var worker=new Thread(()=>{
            var apps=new List<Entry>();
            try{
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach(dynamic item in shell.NameSpace("shell:AppsFolder").Items()){
                    string name=item.Name,path=item.Path;
                    if(String.IsNullOrEmpty(name)||String.IsNullOrEmpty(path))continue;
                    var entry=new Entry{name=name,path=prefix+path,letter=Letter(name),group=Classify(name)};
                    try{
                        string exe=item.ExtendedProperty("System.Link.TargetParsingPath") as string;
                        if(!String.IsNullOrEmpty(exe)&&exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                            entry.exe=exe;
                    }catch(COMException){}
                    apps.Add(entry);
                }
                var zh=StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),true);
                apps.Sort((a,b)=>a.letter==b.letter?zh.Compare(a.name,b.name):String.CompareOrdinal(a.letter,b.letter));
            }catch{}
            IndexNames(apps);
            Dispatcher.BeginInvoke(new Action(()=>{catalog=apps;
                foreach(var button in items){
                    var entry=apps.Find(a=>String.Equals(a.path,button.Tag as string,StringComparison.OrdinalIgnoreCase));
                    if(entry==null)continue;
                    button.ToolTip=entry.name;
                    marks[button].app.path=entry.exe;
                }
                RefreshMarks();
                RefreshCatalogView();}));
            foreach(var app in apps){
                var icon=IconFor(app.path);
                var entry=app;
                Dispatcher.BeginInvoke(new Action(()=>entry.image=icon));
            }
            Dispatcher.BeginInvoke(new Action(()=>{RefreshCatalogView();}));
        });
        worker.IsBackground=true;worker.SetApartmentState(ApartmentState.STA);worker.Start();
    }
    void CreateMenu(){
        launcher=new Window{WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            ShowInTaskbar=false,Topmost=true,ResizeMode=ResizeMode.NoResize,Title="Dock 启动菜单",Owner=this};
        ExcludeFromSwitcher(launcher);
        var root=(Border)System.Windows.Markup.XamlReader.Parse(@"
<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Padding='18,6,18,12' Margin='0' TextElement.Foreground='#F5F5F7' TextElement.FontFamily='Microsoft YaHei UI'>

 <Border.Resources>
  <Style x:Key='GroupPopup' TargetType='ContextMenu'>
   <Setter Property='FontFamily' Value='Microsoft YaHei UI'/>
   <Setter Property='FontSize' Value='13'/>
   <Setter Property='Foreground' Value='#F5F5F7'/>
   <Setter Property='HasDropShadow' Value='False'/>
   <Setter Property='Template'>
    <Setter.Value>
     <ControlTemplate TargetType='ContextMenu'>
      <Border Background='#303238' BorderBrush='#42FFFFFF' BorderThickness='1' CornerRadius='12' Padding='5'>
       <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/>
      </Border>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>
  <Style x:Key='GroupCommand' TargetType='MenuItem'>
   <Setter Property='Foreground' Value='#F5F5F7'/>
   <Setter Property='Template'>
    <Setter.Value>
     <ControlTemplate TargetType='MenuItem'>
      <Grid>
       <Border x:Name='row' MinWidth='164' Height='34' Padding='10,0' Background='Transparent' CornerRadius='8'>
        <DockPanel VerticalAlignment='Center'>
         <Grid Width='26'>
          <Path x:Name='folder' Visibility='Collapsed' HorizontalAlignment='Left' VerticalAlignment='Center'
                Data='M1,4 Q1,2 3,2 H6 L8,4 H13 Q15,4 15,6 V12 Q15,14 13,14 H3 Q1,14 1,12 Z M1,6 H15'
                Stroke='#CDDBEE' StrokeThickness='1.3' StrokeLineJoin='Round'/>
          <TextBlock x:Name='symbol'  Text='{Binding Tag,RelativeSource={RelativeSource TemplatedParent}}' FontFamily='Segoe MDL2 Assets' FontSize='15' Foreground='#CDDBEE' VerticalAlignment='Center'/>
         </Grid>
         <TextBlock x:Name='arrow' DockPanel.Dock='Right' Visibility='Hidden' Text='&#xE76C;' FontFamily='Segoe MDL2 Assets' FontSize='11' Foreground='#C3C3CA' VerticalAlignment='Center'/>
         <TextBlock Text='{Binding Header,RelativeSource={RelativeSource TemplatedParent}}' TextTrimming='CharacterEllipsis' MaxWidth='220' Margin='0,0,10,0'/>
        </DockPanel>
       </Border>
       <Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='4' VerticalOffset='-6' AllowsTransparency='True'
              IsOpen='{Binding IsSubmenuOpen,RelativeSource={RelativeSource TemplatedParent}}'>
        <Border Background='#303238' BorderBrush='#42FFFFFF' BorderThickness='1' CornerRadius='12' Padding='5'>
         <ScrollViewer MaxHeight='408' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' CanContentScroll='False'>
          <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/>
         </ScrollViewer>
        </Border>
       </Popup>
      </Grid>
      <ControlTemplate.Triggers>
       <Trigger Property='HasItems' Value='True'><Setter TargetName='folder' Property='Visibility' Value='Visible'/><Setter TargetName='arrow' Property='Visibility' Value='Visible'/></Trigger>
       <Trigger Property='IsChecked' Value='True'>
        <Setter TargetName='symbol' Property='Text' Value='&#xE73E;'/>
        <Setter TargetName='symbol' Property='Foreground' Value='#75BFFF'/>
       </Trigger>
       <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='row' Property='Background' Value='#21FFFFFF'/></Trigger>
       <Trigger Property='IsSubmenuOpen' Value='True'><Setter TargetName='row' Property='Background' Value='#21FFFFFF'/></Trigger>
      </ControlTemplate.Triggers>
     </ControlTemplate>
    </Setter.Value>
   </Setter>
  </Style>
  <Style TargetType='ScrollBar'>
   <Setter Property='Width' Value='12'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track x:Name='PART_Track' IsDirectionReversed='True' Orientation='Vertical'>
     <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='#70FFFFFF' CornerRadius='3' Margin='6,1'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    </Track>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='Button'><Setter Property='Foreground' Value='White'/><Setter Property='Background' Value='Transparent'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
  <Border x:Name='bg' Background='{TemplateBinding Background}' CornerRadius='9' Padding='6'><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center'/></Border>
  <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='#21FFFFFF'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='Background' Value='#33FFFFFF'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter></Style>
 </Border.Resources>
 <DockPanel>
  <Grid DockPanel.Dock='Top' Height='40' Margin='6,12,6,14'>
   <Border HorizontalAlignment='Right' Background='#52000000' CornerRadius='14' Padding='5'>
    <Grid>
     <Border Name='tabMarker' HorizontalAlignment='Left' Width='92' CornerRadius='9' Background='#36FFFFFF' IsHitTestVisible='False'/>
    <StackPanel Orientation='Horizontal'>
     <Button Name='folderTab' Content='文件夹快捷入口' FontSize='11' Width='92'/>
     <Button Name='az' Content='A–Z' Width='92' Margin='5,0'/>
     <Button Name='groupsTab' Content='自定义分组' Width='92'/>
    </StackPanel>
    </Grid>
   </Border>
   <Border HorizontalAlignment='Left' Background='#19FFFFFF' CornerRadius='14' Height='40' Width='248'>
    <DockPanel Margin='10,0'><TextBlock Text='&#xE721;' FontFamily='Segoe MDL2 Assets' FontSize='13' VerticalAlignment='Center' Margin='0,0,7,0'/>
     <Grid><TextBlock Name='hint' Text='搜索应用、拼音或首字母' Foreground='#C3C3CA' VerticalAlignment='Center'/><TextBox Name='query' Foreground='White' CaretBrush='White' VerticalContentAlignment='Center' Background='Transparent' BorderThickness='0'/></Grid>
    </DockPanel>
   </Border>
  </Grid>
  <Grid Name='pages' ClipToBounds='True'/>
 </DockPanel>
</Border>");
        launcher.Content=root;
        launcher.SourceInitialized+=(s,e)=>AttachTouchpad();
        launcher.IsVisibleChanged+=(s,e)=>{if(!launcher.IsVisible)CancelPan();};
        StylePanel(root);
        launcher.IsVisibleChanged+=(s,e)=>{if(items.Count>0)ToolTipService.SetIsEnabled(items[0],!launcher.IsVisible);};
        search=(TextBox)root.FindName("query");
        LoadGroups();
        pages=(Grid)root.FindName("pages");
        AddPage();
        ((Border)root.FindName("tabMarker")).RenderTransform=tabOffset;
        tabs=new[]{(Button)root.FindName("folderTab"),(Button)root.FindName("az"),(Button)root.FindName("groupsTab")};
        for(int i=0;i<tabs.Length;i++){int index=i;tabs[i].Click+=(s,e)=>SelectView(index);}
        search.TextChanged+=(s,e)=>{CancelPan();((TextBlock)root.FindName("hint")).Visibility=search.Text==""?Visibility.Visible:Visibility.Hidden;Populate();};

        launcher.Deactivated+=(s,e)=>{if(!editing)launcher.Hide();};
        launcher.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;menuMotion.Play(launcher,false);}
            if(e.Key==Key.Enter&&search.IsKeyboardFocused&&firstMatch!=null){e.Handled=true;firstMatch();}
        };
    }
    void Launch(string path){
        launcher.Hide();
        try{
            if(path.StartsWith("shell:"))System.Diagnostics.Process.Start("explorer.exe","\""+path+"\"");
            else System.Diagnostics.Process.Start(path);
        }catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    static readonly string[] groups={"AI 助手","开发工具","虚拟机与终端","办公与笔记","社交与会议","浏览器与网络","影音与创作","游戏","文件与云盘","硬件与监控","生活与工具","系统管理","辅助功能","帮助与维护","其他应用"};
    static readonly string[] patterns={
        "ChatGPT|Ollama|DeepSeek|Copilot|WorkBuddy|超级小爱",
        "Android Studio|Git |IDLE|Intel Advisor|Intel VTune|IntelliJ|JetBrains|Miniforge|Navicat|Node.js|ODBC|Python|Visual Studio|WebStorm",
        "终端|命令提示符|Hyper-V|Ubuntu|Oracle VirtualBox|VMware|Windows PowerShell|WSL|Install RELEASE|vctl",
        "便笺|日历|邮件|记事本|Obsidian|Outlook|Microsoft To Do|Power Automate",
        "腾讯|微信|手机连接|小米互联|Microsoft Teams",
        "Clash|Firefox|Google Chrome|Microsoft Edge|WinSCP|远程桌面",
        "剪映|Microsoft Clipchamp|画图|电影|照片|媒体|录音|截图|相机|Coriander|Clipchamp|PotPlayer|Snipaste|Windows Media|WO Mic",
        "Age of Empires|Deadly Days|Epic Games|Game Bar|Skydive|Solitaire|Stardew|Steam|The Tenants|Tomb Raider|XBOX|QQ游戏|嗜血印",
        "7-Zip|百度网盘|文件资源管理器|隔空传送|OneDrive|Windows 备份",
        "Core Temp|Firmware|Intel|Logi|NVIDIA|TrafficMonitor|性能监视器|资源监视器|系统信息|任务管理器|Windows 内存",
        "地图|高德|天气|时钟|计算器|发财和水鞋|Microsoft 资讯|Microsoft Store|PowerToys|TranslucentTB|Bitwarden|命令面板|单击以执行",
        "Windows|本地安全|步骤记录|磁盘|打印|电脑管家|服务|高级安全|恢复驱动器|计算机管理|控制面板|快速助手|任务计划|设置|事件查看|碎片整理|系统配置|运行|注册表|组件服务|iSCSI",
        "放大镜|讲述人|屏幕键盘|实时字幕|语音访问|字符映射表",
        "卸载|反馈中心|获取帮助|入门|软件许可|用户手册|Uninstall|Install Additional|Git FAQ|Git Release|Steam Support|7-Zip Help|Python .*Manuals|Python .*Docs|Node.js documentation|Node.js website"
    };
    static string Classify(string name){
        if(MatchGroup(name,13))return groups[13];
        for(int i=0;i<13;i++)if(MatchGroup(name,i))return groups[i];
        return groups[14];
    }
    static bool MatchGroup(string name,int i){
        return System.Text.RegularExpressions.Regex.IsMatch(name,"^("+patterns[i]+")",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    static string Letter(string name){
        var s=name.Trim().ToUpperInvariant();
        if(s.Length==0)return "#";
        if(s[0]>='A'&&s[0]<='Z')return s.Substring(0,1);
        if(s[0]<'一'||s[0]>'龥')return "#";
        var bytes=System.Text.Encoding.GetEncoding(936).GetBytes(s.Substring(0,1));
        if(bytes.Length<2)return "#";
        int code=bytes[0]*256+bytes[1];
        int[] edges={45217,45253,45761,46318,46826,47010,47297,47614,48119,49062,49324,49896,50371,50614,50622,50906,51387,51446,52218,52698,52980,53689,54481};
        if(code>55289)return "#";
        for(int i=edges.Length-1;i>=0;i--)if(code>=edges[i])return "ABCDEFGHJKLMNOPQRSTWXYZ"[i].ToString();
        return "#";
    }
    readonly string groupFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GrantDock.groups");
    readonly Dictionary<string,string> overrides=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    void LoadGroups(){
        if(!File.Exists(groupFile))return;
        try{foreach(string line in File.ReadAllLines(groupFile)){
            var fields=line.Split('\t');if(fields.Length==2)overrides[fields[0]]=fields[1];
        }}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string GroupOf(Entry app){
        string value;return overrides.TryGetValue(app.path,out value)?value:app.group;
    }
    List<string> GroupNames(){
        var result=new List<string>(groups);
        foreach(var g in overrides.Values)if(!result.Contains(g))result.Add(g);
        return result;
    }
    void MoveApp(Entry app,string group){
        if(group==null)overrides.Remove(app.path);else overrides[app.path]=group;
        var lines=new List<string>();
        foreach(var pair in overrides)lines.Add(pair.Key+"\t"+pair.Value);
        try{File.WriteAllLines(groupFile,lines);}catch(Exception e){MessageBox.Show(e.Message,"无法保存分组");}
        if(view==2)selected=GroupOf(app);
        Populate();
    }
    Button FindPin(Entry app){
        var identity=AppIdentity.FromTarget(app.path);
        identity.path=app.exe;
        return items.Find(b=>b.Tag!=null&&(String.Equals((string)b.Tag,app.path,StringComparison.OrdinalIgnoreCase)
            ||marks[b].app.Matches(identity)));
    }
    ContextMenu GroupMenu(Entry app,Button pinnedButton=null){
        var root=(Border)launcher.Content;
        var menu=new ContextMenu{Style=(Style)root.FindResource("GroupPopup")};
        var command=(Style)root.FindResource("GroupCommand");
        var existing=pinnedButton??FindPin(app);
        var pin=new MenuItem{Header=existing==null?"固定到 Dock":"取消固定",Style=command,
            Tag=existing==null?"\uE718":"\uE77A"};
        pin.Click+=(s,e)=>{
            if(existing!=null){Unpin(existing);return;}
            if(FindPin(app)!=null)return;
            if(items.Count>=MaxDockItems){MessageBox.Show("Dock 已满，请先取消固定一个项目。");return;}
            Pin(app.path,app);
            Save();
            ResizeDock();
            RefreshMarks();
        };
        menu.Items.Add(pin);
        if(app==null)return menu;
        var move=new MenuItem{Header="移至分组",Style=command};
        foreach(var group in GroupNames()){
            var item=new MenuItem{Header=group,Style=command,IsChecked=GroupOf(app)==group};
            item.Click+=(s,e)=>MoveApp(app,group);move.Items.Add(item);
        }
        menu.Items.Add(move);
        var create=new MenuItem{Header="新建分组…",Tag="\uE710",Style=command};
        create.Click+=(s,e)=>{
            editing=true;
            try{
                string title=Microsoft.VisualBasic.Interaction.InputBox("输入新分组名称","新建分组","").Trim().Replace("\t"," ");
                if(title.Length>0)MoveApp(app,title);
            }finally{editing=false;launcher.Activate();}
        };
        menu.Items.Add(create);
        if(overrides.ContainsKey(app.path)){
            var reset=new MenuItem{Header="恢复自动分组",Tag="\uE777",Style=command};reset.Click+=(s,e)=>MoveApp(app,null);menu.Items.Add(reset);
        }
        return menu;
    }

    int view;
    bool editing;
    string selected=groups[0];
    StackPanel nav;
    Button[] tabs;
    Grid pages;
    DockPanel currentPage;
    void AddPage(){
        currentPage=new DockPanel();
        nav=new StackPanel();
        var rail=new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        DockPanel.SetDock(rail,Dock.Right);
        currentPage.Children.Add(rail);
        grid=new WrapPanel();
        scroll=new ScrollViewer{Content=grid,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        currentPage.Children.Add(scroll);
        pages.Children.Add(currentPage);
    }
    void SelectView(int index){
        CancelPan();
        if(index!=view&&launcher.IsVisible&&!menuMotion.Closing&&pages.ActualWidth>0&&SystemParameters.ClientAreaAnimation){
            var previous=currentPage;
            AddPage();
            Settle(previous,Math.Sign(index-view),0,true,index);
        }else PositionMarker(TabLeft(index));
        view=index;
        if(search.Text.Length==0)Populate();else search.Clear();
        search.Focus();
    }
    void AddRow(string name,UIElement image,Action run,Entry app,bool compact,Button pinnedButton=null){
        if(firstMatch==null)firstMatch=run;
        var stack=new StackPanel{Orientation=Orientation.Vertical};
        int edge=compact?34:48;
        stack.Children.Add(new Viewbox{Child=image,Width=edge,Height=edge});
        stack.Children.Add(new TextBlock{Text=name,Width=compact?84:100,Height=34,LineHeight=16,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            Foreground=Ink("F7F7FA"),TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
            TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,6,0,0),FontSize=12});
        var btn=new Button{Content=stack,ToolTip=name,Width=compact?96:114,Height=compact?92:101};
        btn.Click+=(s,e)=>run();
        if(app!=null||pinnedButton!=null){
            btn.ContextMenu=new ContextMenu();
            btn.PreviewMouseRightButtonDown+=(s,e)=>{btn.ContextMenu=GroupMenu(app,pinnedButton);};
        }
        grid.Children.Add(btn);
    }
    void AppRow(Entry app,bool compact){
        UIElement art=app.image==null?(UIElement)Glyph("\uE71D",20):new Image{Source=app.image};

        AddRow(app.name,art,()=>Launch(app.path),app,compact);
    }
    static readonly string[] folderShortcuts={
        @"C:\Users\guangtuan.zhuang\Documents\需求\sine"
    };
    void ShowFolderShortcuts(){
        foreach(string path in folderShortcuts){
            var icon=IconFor(path,64);
            UIElement art=icon==null?(UIElement)Glyph("\uE8B7",48):new Image{Source=icon};
            AddRow(System.IO.Path.GetFileName(path),art,()=>Launch(path),null,false);
            ((Button)grid.Children[grid.Children.Count-1]).ToolTip=path;
        }
    }
    bool defaultPageReady;
    Rect pageArea;
    void RefreshCatalogView(){
        defaultPageReady=false;
        if(launcher!=null&&launcher.IsVisible)Populate();
    }
    readonly TranslateTransform tabOffset=new TranslateTransform();
    double TabLeft(int index){
        return tabs[index].TranslatePoint(new Point(),(UIElement)tabs[0].Parent).X;
    }
    void PositionMarker(double x){
        tabOffset.BeginAnimation(TranslateTransform.XProperty,null);
        tabOffset.X=x;
    }
    void HighlightView(){
        for(int i=0;i<tabs.Length;i++){
            tabs[i].FontWeight=i==view?FontWeights.SemiBold:FontWeights.Normal;
        }
    }
    void Populate(){
        var area=SystemParameters.WorkArea;
        pageArea=area;
        defaultPageReady=view==0&&search.Text.Length==0;
        string q=search.Text.Trim();
        bool grouped=view==2&&q=="",folders=view==0&&q=="";
        launcher.Width=Math.Min(812,area.Width);
        launcher.Left=area.Left+(area.Width-launcher.Width)/2;
        launcher.Height=Math.Min(762,area.Height);
        launcher.Top=area.Bottom-launcher.Height;
        HighlightView();
        grid.Children.Clear();nav.Children.Clear();scroll.ScrollToTop();firstMatch=null;
        nav.Width=grouped?162:q!=""||folders?0:32;
        ((ScrollViewer)nav.Parent).Width=nav.Width;
        DockPanel.SetDock((UIElement)nav.Parent,grouped?Dock.Left:Dock.Right);
        if(folders){ShowFolderShortcuts();return;}
        if(grouped){
            var choices=GroupNames().FindAll(g=>catalog.Exists(a=>GroupOf(a)==g));
            if(choices.Count>0&&!choices.Contains(selected))selected=choices[0];
            foreach(string g in choices){
                var label=new DockPanel{Width=124};
                var count=Caption(catalog.FindAll(a=>GroupOf(a)==g).Count.ToString(),12);count.Foreground=Ink("C2C7D4");DockPanel.SetDock(count,Dock.Right);
                label.Children.Add(count);
                var title=Caption(g,13);title.Foreground=Brushes.White;title.TextTrimming=TextTrimming.CharacterEllipsis;label.Children.Add(title);
                var choice=new Button{Content=label,Height=36,Width=146,ToolTip=g,Background=g==selected?Ink("36FFFFFF"):Brushes.Transparent};
                choice.Click+=(s,e)=>{selected=g;Populate();};nav.Children.Add(choice);
            }
            var header=Caption(selected+"     ·     右键应用可调整分组",13);
            header.Foreground=Ink("D4DAE4");header.Width=560;header.Margin=new Thickness(12,8,0,8);grid.Children.Add(header);
            foreach(var app in catalog)if(GroupOf(app)==selected)AppRow(app,false);
        }else{
            var anchors=new Dictionary<string,TextBlock>();
            foreach(var app in Results(q)){
                if(q==""&&!anchors.ContainsKey(app.letter)){
                    var head=Caption(app.letter,15);
                    head.FontWeight=FontWeights.Normal;head.Foreground=Brushes.White;
                    head.Margin=new Thickness(15,10,0,14);head.Width=Math.Max(96,launcher.Width-122);
                    anchors[app.letter]=head;grid.Children.Add(head);
                }
                AppRow(app,true);
            }
            if(q=="")foreach(char ch in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ"){
                string key=ch.ToString();
                var letter=Caption(key,11);
                letter.Foreground=Ink(anchors.ContainsKey(key)?"D9DDE8":"737682");
                var jump=TileButton(letter,key,()=>{
                    if(anchors.ContainsKey(key))scroll.ScrollToVerticalOffset(anchors[key].TranslatePoint(new Point(),grid).Y-6);
                });
                jump.MouseEnter+=(s,e)=>jump.Background=Ink("30FFFFFF");letter.HorizontalAlignment=HorizontalAlignment.Center;
                jump.Height=Math.Max(12,Math.Floor((launcher.Height-86)/27));jump.IsEnabled=anchors.ContainsKey(key);nav.Children.Add(jump);
            }
        }
        if(catalog.Count==0||grid.Children.Count==0){var empty=Caption(catalog.Count==0?"正在读取应用…":"没有匹配的应用",14);empty.Foreground=Brushes.White;grid.Children.Add(empty);}
    }

    readonly PanelMotion menuMotion=new PanelMotion(12);
    static void StylePanel(Border panel){
        panel.Background=Grad("F332353A","F52B2B2F");
        panel.CornerRadius=new CornerRadius(18);
        panel.BorderThickness=new Thickness(1);
        panel.BorderBrush=Ink("42FFFFFF");
    }
    sealed class PanelMotion {
        readonly double travel;
        readonly TranslateTransform offset=new TranslateTransform();
        public bool Closing {get;private set;}
        public PanelMotion(double travel){this.travel=travel;}
        public void Play(Window window,bool opening){
            var panel=(Border)window.Content;
            panel.RenderTransform=offset;
            bool fresh=opening&&!window.IsVisible;
            double opacity=fresh?0:panel.Opacity;
            double start=fresh?travel:offset.Y;
            Closing=!opening;
            if(!SystemParameters.ClientAreaAnimation){
                if(!opening)window.Hide();
                panel.BeginAnimation(UIElement.OpacityProperty,null);
                offset.BeginAnimation(TranslateTransform.YProperty,null);
                return;
            }
            var duration=new Duration(TimeSpan.FromMilliseconds(opening?145:90));
            var ease=new CubicEase{EasingMode=opening?EasingMode.EaseOut:EasingMode.EaseIn};
            var fade=new DoubleAnimation(opacity,opening?1:0,duration){EasingFunction=ease};
            if(!opening)fade.Completed+=(s,e)=>{
                if(Closing&&window.Content==panel&&window.IsVisible)window.Hide();
            };
            panel.BeginAnimation(UIElement.OpacityProperty,fade);
            offset.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(start,opening?0:travel,duration){EasingFunction=ease});
        }
    }
    void ToggleLauncher(){
        if(closed)return;
        if(launcher==null)CreateMenu();
        if(launcher.IsVisible&&!menuMotion.Closing){menuMotion.Play(launcher,false);return;}
        if(!defaultPageReady||pageArea!=SystemParameters.WorkArea)SelectView(0);
        else scroll.ScrollToTop();
        menuMotion.Play(launcher,true);
        launcher.Show();launcher.Activate();search.Focus();
    }
}
