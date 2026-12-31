using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading;

partial class Bar {
    static readonly string[] metricNames={"CPU","内存","硬盘温度","硬盘占用"};
    readonly TextBlock[] readings=new TextBlock[metricNames.Length];
    readonly StackPanel metrics=new StackPanel{Orientation=Orientation.Horizontal};
    readonly StackPanel controls=new StackPanel{Orientation=Orientation.Horizontal};

    readonly TextBlock timeText=new TextBlock{TextAlignment=TextAlignment.Center,Foreground=Brushes.White,FontSize=13};
    readonly Viewbox rightBox=new Viewbox();
    readonly ManualResetEvent shutdown=new ManualResetEvent(false);
    void Shortcut(byte key){
        if(GetAsyncKeyState(91)<0||GetAsyncKeyState(92)<0)return;
        keybd_event(91,0,1,UIntPtr.Zero);
        keybd_event(key,0,0,UIntPtr.Zero);
        keybd_event(key,0,2,UIntPtr.Zero);
        keybd_event(91,0,3,UIntPtr.Zero);
    }
    Border StatusButton(UIElement child,string hint,Action action){
        var b=new Border{Child=child,Background=Brushes.Transparent,Padding=new Thickness(6,2,6,2),CornerRadius=new CornerRadius(6),VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand,ToolTip=hint};
        b.MouseEnter+=(s,e)=>b.Background=new SolidColorBrush(Col("26FFFFFF"));
        b.MouseLeave+=(s,e)=>b.Background=Brushes.Transparent;
        b.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;action();};
        return b;
    }
    static TextBlock Symbol(string glyph){
        return new TextBlock{Text=glyph,Foreground=Brushes.White,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,5,0)};
    }
    void UpdateStatus(){
        timeText.Text=DateTime.Now.ToString("MM/dd ddd  HH:mm");
    }
    void AddStatus(bool test){
        for(int j=0;j<metricNames.Length;j++){
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,0,6,0)};
            row.Children.Add(new TextBlock{Text=metricNames[j],Foreground=Ink("D1DFEE"),FontSize=12,VerticalAlignment=VerticalAlignment.Center});
            readings[j]=new TextBlock{Text="—",Foreground=Brushes.White,FontSize=12.5,FontWeight=FontWeights.SemiBold,Width=43,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(readings[j]);metrics.Children.Add(row);
        }
        metrics.ToolTip="CPU 和内存占用率 · 硬盘温度和活动时间\n— 表示当前传感器没有提供读数";

        rightBox.Child=controls;
        rightBox.HorizontalAlignment=HorizontalAlignment.Right;
        rightBox.Margin=new Thickness(0,0,8,0);
        rightBox.StretchDirection=StretchDirection.DownOnly;
        statusRoot.ContextMenu=tray.ContextMenu;
        statusRoot.Children.Add(rightBox);
        controls.Children.Add(metrics);
        controls.Children.Add(new Border{Width=1,Height=15,Background=Ink("55FFFFFF"),Margin=new Thickness(4,0,10,0)});
        var quick=new StackPanel{Orientation=Orientation.Horizontal,Height=22};
        quick.Children.Add(connection);
        quick.Children.Add(sound);
        overflowButton=StatusButton(Symbol("\uE70E"),"收起的图标",()=>TogglePanel(true));
        overflowButton.Visibility=Visibility.Collapsed;
        controls.Children.Add(overflowButton);
        controls.Children.Add(inlineTray);
        controls.Children.Add(StatusButton(quick,"控制中心",()=>TogglePanel(false)));
        var notifications=new StackPanel{Orientation=Orientation.Horizontal};
        notifications.Children.Add(timeText);
        notifications.Children.Add(Symbol("\uEA8F"));
        controls.Children.Add(StatusButton(notifications,"通知和日历  Win + N",()=>Shortcut(78)));
        UpdateStatus();
        if(test){
            try{DrawInline(ReadTray());}catch{}
            var sample=new Sensors();
            Thread.Sleep(250);
            ShowSample(sample.Read());connection.Text=Connection();sound.Text=Speaker();return;
        }
        var tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        RefreshIcons();
        int ticks=0;
        tick.Tick+=(s,e)=>{UpdateStatus();if(++ticks%15==0)RefreshIcons();};tick.Start();
        Closed+=(s,e)=>{shutdown.Set();tick.Stop();};
        var thread=new Thread(()=>{
            var reader=new Sensors();
            while(!shutdown.WaitOne(1000)){
                try{
                    var values=reader.Read();
                    string net=Connection(),speaker=Speaker();
                    Dispatcher.BeginInvoke(new Action(()=>{ShowSample(values);connection.Text=net;sound.Text=speaker;}));
                }catch(Exception){if(shutdown.WaitOne(2000))return;}
            }
        });
        thread.IsBackground=true;thread.Start();
    }
    void ShowSample(string[] values){
        for(int i=0;i<readings.Length;i++)readings[i].Text=values[i];
    }
}







