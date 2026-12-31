using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.Generic;
partial class Bar:Window{
 Canvas c=new Canvas();
 Border tray=new Border(),line=new Border{Width=1,Background=Ink("66FFFFFF")};
 List<Button> items=new List<Button>();

 string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GrantDock.txt");
 double u;
 static Color Col(string s){return (Color)ColorConverter.ConvertFromString("#"+s);}
 static Brush Grad(string a,string b){return new LinearGradientBrush(Col(a),Col(b),90);}
 Button Add(string name,string target,string glyph,string a,string b){
 bool pin=glyph=="";
 var face=new Border{Background=Grad(a,b),CornerRadius=new CornerRadius(15),Width=64,Height=64,BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Col("60FFFFFF"))};
 face.Child=new TextBlock{Text=pin?"\uE8B7":glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=39,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
 var art=VectorIcon(Directory.Exists(target)?"explorer.exe":target);
 BitmapSource native=null;
 try{native=ShellArt(target,pin);}catch(Exception){/* Keep the vector fallback. */}

 var layers=new Grid{Width=64,Height=64};
 if(target=="@start"){
     var window=(System.Windows.Shapes.Path)art;
     window.Fill=new LinearGradientBrush(Col("66D8FF"),Col("1675F9"),new Point(0,0),new Point(.8,1));
     layers.Children.Add(window);
 }else if(native!=null){
     var picture=new Image{Source=native,Margin=new Thickness(4),Stretch=Stretch.Uniform};
     RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
     layers.Children.Add(picture);
 }else{
     face.Width=face.Height=52;
     face.Child=new Viewbox{Child=new Grid{Width=64,Height=64,Children={art??new TextBlock{Text=glyph}}}};
     layers.Children.Add(face);
 }
 var btn=new Button{Content=new Viewbox{Child=layers},Tag=pin?target:null,Cursor=Cursors.Hand,ToolTip=name,Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
 ToolTipService.SetInitialShowDelay(btn,180);ToolTipService.SetPlacement(btn,System.Windows.Controls.Primitives.PlacementMode.Top);

 btn.Click+=(s,e)=>OpenItem(btn,target,name);
 var menu=new ContextMenu();AddSizes(menu);
 if(pin){
 var remove=new MenuItem{Header="取消固定 "+name};remove.Click+=(s,e)=>Unpin(btn);menu.Items.Add(remove);
 }
 var quit=new MenuItem{Header="退出 Dock"};quit.Click+=(s,e)=>Close();menu.Items.Add(quit);btn.ContextMenu=menu;
 items.Insert(pin?items.Count-2:items.Count,btn);c.Children.Add(btn);AddMark(btn,target);return btn;
 }
 const string terminalApp=prefix+"Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";
 const string chatApp=prefix+"OpenAI.Codex_2p2nqsd0c76g0!App";
 readonly Dictionary<string,string> regularApps=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
     {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Tencent\Weixin\Weixin.exe"),"微信"},
     {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Google\Chrome\Application\chrome.exe"),"Google Chrome"},
     {"explorer.exe","文件资源管理器"},
     {terminalApp,"Windows 终端"},
     {chatApp,"ChatGPT"},
     {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Microsoft VS Code\Code.exe"),"VS Code"}
 };
 const int MaxDockItems=22;
 void Unpin(Button button){
     if(!marks.ContainsKey(button)||button.Tag==null)return;
     c.Children.Remove(marks[button].dot);
     marks.Remove(button);
     items.Remove(button);
     c.Children.Remove(button);
     Save();
     ResizeDock();
     if(launcher!=null&&launcher.IsVisible&&view==2)Populate();
 }
 void Pin(string path,Entry app=null){
     if(items.Count>=MaxDockItems||items.Exists(t=>String.Equals(t.Tag as string,path,StringComparison.OrdinalIgnoreCase)))return;
     string name;
     if(path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){
         if(path.Length==prefix.Length)return;
         if(app==null)app=catalog.Find(a=>String.Equals(a.path,path,StringComparison.OrdinalIgnoreCase));
         if(app!=null)name=app.name;
         else if(!regularApps.TryGetValue(path,out name))name=path.Substring(prefix.Length);
     }else if(!regularApps.TryGetValue(path,out name)&&!File.Exists(path)&&!Directory.Exists(path))return;
     var button=Add(name??Path.GetFileName(path),path,"","8394AC","394864");
     if(app!=null)marks[button].app.path=app.exe;
 }
 void Save(){
 try{File.WriteAllLines(file,items.FindAll(t=>t.Tag!=null).ConvertAll(t=>(string)t.Tag));}catch(Exception ex){MessageBox.Show(ex.Message);}
 }
 readonly string sizeFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GrantDock.size");
 const int DefaultPercent=80;
 int percent=DefaultPercent;
 double UnitSize(){return Math.Min(.66*percent,Math.Max(220,SystemParameters.WorkArea.Width-Math.Min(680,SystemParameters.WorkArea.Width*.48))/(items.Count+2.6));}
 void ResizeDock(){
     if(source==null)Fit();else Place();
 }
 void ChangeSize(int value){
     value=Math.Max(60,Math.Min(150,value));
     if(value==percent)return;
     percent=value;
     ResizeDock();
     try{File.WriteAllText(sizeFile,percent.ToString());}
     catch(Exception ex){MessageBox.Show(ex.Message,"无法保存 Dock 大小");}
 }
 void AddSizes(ContextMenu menu){
     var manage=new MenuItem{Header="管理托盘图标"};
     manage.Click+=(s,e)=>Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>TogglePanel(true,true)));
     menu.Items.Add(manage);
     AddWinSetting(menu);
     var sizes=new MenuItem{Header="Dock 大小",InputGestureText="Ctrl + 滚轮"};
     for(int i=60;i<=150;i+=10){
         int value=i;
         var option=new MenuItem{Header=value+"%"+(value==DefaultPercent?"（默认）":"")};
         option.Click+=(s,e)=>ChangeSize(value);
         sizes.Items.Add(option);
         menu.Opened+=(s,e)=>option.IsChecked=percent==value;
     }
     menu.Items.Add(sizes);
 }
 bool animating;
 double[] sizes;
 readonly System.Diagnostics.Stopwatch frameClock=new System.Diagnostics.Stopwatch();
 void StartMotion(){
     if(animating || closed)return;
     animating=true;
     frameClock.Restart();
     CompositionTarget.Rendering+=RenderFrame;
 }
 void StopMotion(){
     if(!animating)return;
     animating=false;
     CompositionTarget.Rendering-=RenderFrame;
     frameClock.Stop();
 }
 void RenderFrame(object sender,EventArgs args){
     double dt=frameClock.Elapsed.TotalSeconds;
     if(dt<.001)return;
     frameClock.Restart();
     Draw(IsMouseOver?Mouse.GetPosition(c).X:-999,false,dt);
 }
 void Fit(){
     Rect r=SystemParameters.WorkArea;
     u=UnitSize();
     Width=r.Width;
     Height=Math.Ceiling(1.5*u+21);
     Left=r.Left+(r.Width-Width)/2;
     Top=(anchor??r.Bottom)-Height-8;
     sizes=new double[items.Count];
     tray.CornerRadius=new CornerRadius(u*.31);
     tray.Width=Width;
     double dpiScale=PixelScale();
     tray.Height=Math.Ceiling(u*1.1*dpiScale)/dpiScale;
     tray.BorderThickness=new Thickness(1/dpiScale);tray.BorderBrush=Ink("55FFFFFF");
     line.Width=1/dpiScale;

     StatusSize();
     Canvas.SetBottom(tray,0);
     line.Height=.52*u;
     line.RenderTransform=new TranslateTransform();
     Canvas.SetBottom(line,.29*u);
     foreach(var item in items){
         item.Width=item.Height=Math.Round(.8*u*dpiScale)/dpiScale;
         item.RenderTransform=new MatrixTransform();
         RenderOptions.SetBitmapScalingMode(item,BitmapScalingMode.HighQuality);
         Canvas.SetBottom(item,Math.Round((tray.Height-item.Height)*dpiScale/2)/dpiScale);
     }
     Draw(-999,true);
     tray.Background=Frost(dpiScale);
     if(IsMouseOver)StartMotion();
 }
 void Draw(double mouse,bool instant,double dt=1.0/60){
     double w=.6*u;
     bool moving=false;
     double blend=instant?1:1-Math.Exp(-dt/(mouse<0?.052:.028));
     for(int i=0;i<items.Count;i++){
         double dx=(mouse-Width/2)/u+(items.Count-1)*.5-i-(i>=items.Count-2?.15:-.15);
         double goal=u*(.8+.23*Math.Exp(-dx*dx*.85));
         sizes[i]+=(goal-sizes[i])*blend;
         if(Math.Abs(goal-sizes[i])>.04)moving=true;
         else sizes[i]=goal;
         w+=sizes[i]+.2*u;
     }
     double x=(Width-w)/2;
     double pixel=PixelScale();
     tray.Width=Math.Round(w*pixel)/pixel;
     Canvas.SetLeft(tray,Math.Round(x*pixel)/pixel);

     
     x+=.15*u;
     for(int i=0;i<items.Count;i++){
         if(i==items.Count-2){
             ((TranslateTransform)line.RenderTransform).X=Math.Round((x+.15*u)*pixel)/pixel;
             x+=.3*u;
         }
         var item=items[i];
         double edge=moving?sizes[i]:Math.Round(sizes[i]*pixel)/pixel;
         double left=x+.1*u;
         if(!moving)left=Math.Round(left*pixel)/pixel;
         ((TranslateTransform)marks[item].dot.RenderTransform).X=Math.Round((left+edge/2)*pixel)/pixel;
         double scale=edge/item.Width;
         // Keep the bottom edge fixed as each icon grows.
         ((MatrixTransform)item.RenderTransform).Matrix=new Matrix(scale,0,0,scale,left,(item.Height-edge)*.58);
         x+=sizes[i]+.2*u;
     }
     if(!moving)StopMotion();
 }

 Bar(bool test){
 UseLayoutRounding=true;SnapsToDevicePixels=true;
 TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
 TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
 RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);

 try{
     int saved;
     if(File.Exists(sizeFile)&&int.TryParse(File.ReadAllText(sizeFile),out saved)&&saved>=60&&saved<=150&&saved%10==0)percent=saved;
 }catch(IOException){}catch(UnauthorizedAccessException){}
 tray.ContextMenu=new ContextMenu();AddSizes(tray.ContextMenu);
 var exit=new MenuItem{Header="退出 Dock"};exit.Click+=(s,e)=>Close();tray.ContextMenu.Items.Add(exit);
 PreviewMouseWheel+=(s,e)=>{
     if(Keyboard.Modifiers!=ModifierKeys.Control)return;
     ChangeSize(percent+Math.Sign(e.Delta)*10);e.Handled=true;
 };
 ExcludeFromSwitcher(this);
 Title="Dock";WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=null;ResizeMode=ResizeMode.NoResize;Topmost=true;ShowInTaskbar=false;ShowActivated=false;Content=c;
 tray.Background=Grad("CF293141","D5202633");tray.BorderBrush=new SolidColorBrush(Col("88FFFFFF"));tray.BorderThickness=new Thickness(1);tray.CornerRadius=new CornerRadius(22);
 tray.BorderThickness=new Thickness(0,1,0,0);
 c.Children.Add(tray);c.Children.Add(line);
 AddStatus(test);
 Add("开始","@start","\uECA5","62B9FF","0955DB");
 Add("下载","shell:Downloads","\uE896","82DBFF","2875F0");
 Add("回收站","shell:RecycleBinFolder","\uE74D","B7C7D8","72889E");
 if(File.Exists(file))foreach(string path in File.ReadAllLines(file))Pin(path);
 else foreach(string path in regularApps.Keys)Pin(path);
 Fit();AllowDrop=true;
 Drop+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){foreach(string path in (string[])e.Data.GetData(DataFormats.FileDrop))Pin(path);Save();ResizeDock();}};
 MouseMove+=(s,e)=>StartMotion();MouseEnter+=(s,e)=>StartMotion();MouseLeave+=(s,e)=>StartMotion();
 Closed+=(s,e)=>StopMotion();
 #if SMOKE
 Loaded+=(s,e)=>{var stop=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};stop.Tick+=(x,y)=>{stop.Stop();Close();};stop.Start();};
#endif
 #if MENUTEST
 Loaded+=(s,e)=>LoadApps();
 return;
 #endif
 if(!test){
 SourceInitialized+=(s,e)=>Attach();
 Loaded+=(s,e)=>{ShowHeader();StartMarks();ConfigureWin(!File.Exists(disabledFile));LoadApps();};
 Closing+=(s,e)=>ConfigureWin(false);
 }
 if(test)Loaded+=(s,e)=>{
 Fit();RefreshMarks();UpdateLayout();RenderBar();PreviewHeader();Close();
 };
 }
 [STAThread] static void Main(string[] args){
 if(args.Length==2 && args[0]=="--restore"){WatchTaskbar(args[1]);return;}
 bool first;using(var mutex=new System.Threading.Mutex(true,"GrantDock"+args.Length,out first)){if(first)new Application().Run(new Bar(args.Length>0));}
 }
}






















