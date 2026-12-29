using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Runtime.InteropServices;

partial class Bar {
    Window statusWindow;
    readonly Grid statusRoot=new Grid{Background=Grad("D5222436","D1191C2A"),UseLayoutRounding=true};
    static double HeaderHeight(){return 30;}
    void StatusSize(){
        double h=HeaderHeight();
        statusRoot.Width=Width;statusRoot.Height=h;
        rightBox.MaxWidth=Width-16;
        rightBox.Height=h-2;
        if(statusWindow!=null){
            statusWindow.Width=Width;statusWindow.Height=h;
            statusWindow.Left=Left;statusWindow.Top=0;
        }
    }
    void ShowHeader(){
        if(topInset<=0)return;
        statusWindow=new Window{Title="Dock 状态栏",Owner=this,WindowStyle=WindowStyle.None,
            ShowInTaskbar=false,ShowActivated=false,ResizeMode=ResizeMode.NoResize,Topmost=true,
            AllowsTransparency=true,Background=Brushes.Transparent,Content=statusRoot};
        ExcludeFromSwitcher(statusWindow);
        statusWindow.SourceInitialized+=(s,e)=>{
            if(EnableAcrylic(new WindowInteropHelper(statusWindow).Handle))
                statusRoot.Background=Grad("80212638","77161B2B");
        };
        StatusSize();
        statusWindow.Show();
    }
    void PreviewHeader(){
        var size=new Size(statusRoot.Width,statusRoot.Height);
        statusRoot.Measure(size);statusRoot.Arrange(new Rect(size));statusRoot.UpdateLayout();
        double scale=PixelScale();
        var picture=new RenderTargetBitmap((int)Math.Round(size.Width*scale),(int)Math.Round(size.Height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        picture.Render(statusRoot);Export(picture,"Dock-top.png");
    }
}


