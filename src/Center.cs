using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Diagnostics;

partial class Bar {
    Window flyout;
    StackPanel panelBody;
    bool trayOpen;
    readonly PanelMotion centerMotion=new PanelMotion(-12);
    void ClosePanel(){
        if(trayOpen)flyout.Hide();else centerMotion.Play(flyout,false);
    }
    DateTime lastHide;
    static SolidColorBrush Ink(string color){return new SolidColorBrush(Col(color));}
    static TextBlock Caption(string text,double size){
        return new TextBlock{Text=text,FontSize=size,FontFamily=new FontFamily("Microsoft YaHei UI"),Foreground=Ink("F5F5F7"),VerticalAlignment=VerticalAlignment.Center};
    }
    static Border TileButton(UIElement face,string hint,Action click){
        var tile=new Border{Child=face,CornerRadius=new CornerRadius(12),Background=Brushes.Transparent,Cursor=Cursors.Hand,ToolTip=hint,Focusable=true};
        tile.MouseEnter+=(s,e)=>tile.Background=Ink("21FFFFFF");
        tile.MouseLeave+=(s,e)=>tile.Background=Brushes.Transparent;
        tile.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;click();};
        tile.KeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.Space){e.Handled=true;click();}};
        return tile;
    }
    static Border Group(UIElement content){
        return new Border{CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1),BorderBrush=Ink("12FFFFFF"),Background=Ink("15FFFFFF"),Child=content,Padding=new Thickness(9)};
    }
    static TextBlock Glyph(string code,double size){
        var text=Caption(code,size);text.FontFamily=new FontFamily("Segoe MDL2 Assets");text.HorizontalAlignment=HorizontalAlignment.Center;return text;
    }
    void OpenSetting(string path){
        flyout.Hide();
        try{Process.Start("ms-settings:"+path);}catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    Border SettingRow(string code,string name,string color,string target){
        var row=new StackPanel{Orientation=Orientation.Horizontal,Height=47};
        var glyph=Glyph(code,16);glyph.Foreground=Brushes.White;
        row.Children.Add(new Border{Child=glyph,Width=32,Height=32,Background=Ink(color),CornerRadius=new CornerRadius(10),Margin=new Thickness(4,0,10,0)});
        var title=Caption(name,13);title.FontWeight=FontWeights.SemiBold;title.Width=73;
        row.Children.Add(title);
        var arrow=Glyph("\uE76C",10);arrow.Foreground=Ink("C3C3CA");row.Children.Add(arrow);
        return TileButton(row,name+"设置",()=>OpenSetting(target));
    }
    static bool Audio(Action<Volume> action){
        Enumerator devices=null;Endpoint endpoint=null;Volume volume=null;
        try{
            devices=(Enumerator)new Devices();
            devices.GetDefaultAudioEndpoint(0,0,out endpoint);
            var id=typeof(Volume).GUID;
            endpoint.Activate(ref id,23,IntPtr.Zero,out volume);
            action(volume);return true;
        }catch{return false;}
        finally{
            if(volume!=null)Marshal.ReleaseComObject(volume);
            if(endpoint!=null)Marshal.ReleaseComObject(endpoint);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
    }
    static void Media(byte code){
        keybd_event(code,0,1,UIntPtr.Zero);keybd_event(code,0,3,UIntPtr.Zero);
    }
    void CenterPanel(StackPanel host){
        var header=new DockPanel{Margin=new Thickness(6,0,4,12)};
        var settings=TileButton(Glyph("\uE713",18),"系统设置",()=>OpenSetting(""));
        settings.Padding=new Thickness(7);DockPanel.SetDock(settings,Dock.Right);
        header.Children.Add(settings);
        var heading=Caption("控制中心",19);heading.FontWeight=FontWeights.SemiBold;header.Children.Add(heading);
        host.Children.Add(header);
        var top=new StackPanel{Orientation=Orientation.Horizontal};
        var left=new StackPanel{Width=139};
        left.Children.Add(SettingRow(connection.Text,connection.Text=="\uE839"?"以太网":"网络","1685F9","network-status"));
        left.Children.Add(SettingRow("\uE702","蓝牙","3679F6","bluetooth"));
        left.Children.Add(SettingRow("\uE7F4","显示器","6965E7","display"));
        top.Children.Add(Group(left));
        var right=new StackPanel{Width=139};
        right.Children.Add(SettingRow("\uEA8F","通知","F16D56","notifications"));
        right.Children.Add(SettingRow("\uE767","声音","C05ACB","sound"));
        right.Children.Add(SettingRow("\uE945","电源","20A68D","powersleep"));
        var card=Group(right);card.Margin=new Thickness(10,0,0,0);top.Children.Add(card);
        host.Children.Add(top);

        var audio=new StackPanel{Margin=new Thickness(6,2,6,4)};
        var line=new DockPanel{Margin=new Thickness(1,0,1,9)};
        var number=Caption("",13);DockPanel.SetDock(number,Dock.Right);line.Children.Add(number);
        var label=Caption("音量",14);label.FontWeight=FontWeights.SemiBold;line.Children.Add(label);
        audio.Children.Add(line);
        var bar=new Grid{Height=30,Background=Brushes.Transparent,Cursor=Cursors.Hand};
        bar.Children.Add(new Border{Height=8,Background=Ink("38FFFFFF"),CornerRadius=new CornerRadius(4)});
        var fill=new Border{Height=8,Background=Ink("75BFFF"),CornerRadius=new CornerRadius(4),HorizontalAlignment=HorizontalAlignment.Left};
        bar.Children.Add(fill);
        var knob=new Border{Width=14,Height=14,Background=Brushes.White,CornerRadius=new CornerRadius(7),HorizontalAlignment=HorizontalAlignment.Left};
        bar.Children.Add(knob);
        Action<double> draw=v=>{
            fill.Width=v*bar.ActualWidth;
            knob.Margin=new Thickness(v*Math.Max(0,bar.ActualWidth-knob.Width),0,0,0);
        };
        Action<double> set=x=>{
            float v=(float)Math.Max(0,Math.Min(1,x/bar.ActualWidth));
            Audio(a=>{a.SetScalar(v,IntPtr.Zero);if(v>0)a.SetMute(0,IntPtr.Zero);});
            draw(v);number.Text=Math.Round(v*100)+"%";
        };
        bar.MouseLeftButtonDown+=(s,e)=>{bar.CaptureMouse();set(e.GetPosition(bar).X);};
        bar.MouseMove+=(s,e)=>{if(bar.IsMouseCaptured)set(e.GetPosition(bar).X);};
        bar.MouseLeftButtonUp+=(s,e)=>bar.ReleaseMouseCapture();
        var muteGlyph=Glyph("\uE767",18);
        var mute=TileButton(muteGlyph,"静音 / 恢复",()=>Audio(a=>{int m;a.GetMute(out m);a.SetMute(1-m,IntPtr.Zero);}));
        mute.Width=34;mute.Height=32;mute.Margin=new Thickness(0,0,6,0);
        var track=new DockPanel();track.Children.Add(mute);track.Children.Add(bar);audio.Children.Add(track);
        var soundGroup=Group(audio);soundGroup.Margin=new Thickness(0,10,0,10);host.Children.Add(soundGroup);
        Action refresh=()=>{
            if(bar.IsMouseCaptured)return;
            if(!Audio(a=>{
                int m;float v;a.GetMute(out m);a.Scalar(out v);
                draw(v);fill.Opacity=m==0?1:.4;
                number.Text=m==0?Math.Round(100*v)+"%":"已静音";
                muteGlyph.Text=m==0?"\uE767":"\uE74F";
            }))number.Text="无输出设备";
        };
        var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
        bar.Loaded+=(s,e)=>{refresh();poll.Start();};
        poll.Tick+=(s,e)=>{if(panelBody!=host||!flyout.IsVisible||closed)poll.Stop();else refresh();};
        var media=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        string[] icons={"\uE892","\uE768  \uE769","\uE893"},tips={"上一首","播放 / 暂停","下一首"};
        byte[] keys={177,179,176};
        for(int i=0;i<3;i++){
            byte code=keys[i];var b=TileButton(Glyph(icons[i],17),tips[i],()=>Media(code));
            b.Width=92;b.Height=36;media.Children.Add(b);
        }
        host.Children.Add(Group(media));
    }
    void TogglePanel(bool isTray,bool manage=false){
        if(closed)return;
        if(!manage&&flyout!=null&&flyout.IsVisible&&trayOpen==isTray){
            if(!isTray&&centerMotion.Closing)centerMotion.Play(flyout,true);
            else ClosePanel();
            return;
        }
        if(!manage&&flyout!=null&&!flyout.IsVisible&&trayOpen==isTray&&(DateTime.UtcNow-lastHide).TotalMilliseconds<160)return;
        trayOpen=isTray;
        if(flyout==null){
            flyout=new Window{Title="Dock 面板",Owner=this,WindowStyle=WindowStyle.None,AllowsTransparency=true,
                Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Topmost=true,SizeToContent=SizeToContent.WidthAndHeight};
            ExcludeFromSwitcher(flyout);
            flyout.Deactivated+=(s,e)=>{flyout.Hide();lastHide=DateTime.UtcNow;};
            flyout.KeyDown+=(s,e)=>{if(e.Key==Key.Escape)ClosePanel();};
            flyout.SizeChanged+=(s,e)=>PositionPanel();
        }
        panelBody=new StackPanel{Width=isTray?420:328};
        var chrome=new Border{Margin=new Thickness(14),Padding=new Thickness(isTray?14:18),
            Effect=new DropShadowEffect{BlurRadius=19,ShadowDepth=4,Direction=270,Opacity=.26},Child=panelBody};
        if(isTray){
            chrome.Background=Grad("FB343B49","FA202631");
            chrome.CornerRadius=new CornerRadius(23);
            chrome.BorderBrush=Ink("48FFFFFF");
            chrome.BorderThickness=new Thickness(1/PixelScale());
            RenderOptions.SetBitmapScalingMode(chrome,BitmapScalingMode.HighQuality);
        }
        else StylePanel(chrome);
        flyout.Content=chrome;
        if(isTray)TrayPanel(panelBody,manage);else CenterPanel(panelBody);
        chrome.Measure(new Size(500,900));
        var area=SystemParameters.WorkArea;
        flyout.Left=area.Right-chrome.DesiredSize.Width;
        flyout.Top=area.Top;
        if(!isTray)centerMotion.Play(flyout,true);
        flyout.Show();PositionPanel();flyout.Activate();
    }
    void PositionPanel(){
        var area=SystemParameters.WorkArea;
        flyout.Left=area.Right-flyout.ActualWidth;
        flyout.Top=area.Top;
    }
}





