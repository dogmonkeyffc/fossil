using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

partial class Bar {
    // Native POINTER_TOUCH_INFO including its embedded POINTER_INFO.
    [StructLayout(LayoutKind.Sequential)]
    struct PadContact {
        public uint type,id,frame,flags;
        public IntPtr device,window;
        public int pixelX,pixelY,x,y,rawPixelX,rawPixelY,rawX,rawY;
        public uint time,history,input,keys;
        public ulong counter;
        public uint buttonChange,touchFlags,mask;
        public int left,top,right,bottom,rawLeft,rawTop,rawRight,rawBottom;
        public uint orientation,pressure;
    }
    [DllImport("user32.dll")]
    static extern bool RegisterTouchpadCapableWindow(IntPtr hwnd,bool enable);
    [DllImport("user32.dll")]
    static extern bool GetPointerFrameTouchpadInfo(uint id,ref uint count,[Out] PadContact[] contacts);

    readonly PadContact[] contacts=new PadContact[5];
    uint frameId, sampleTime;
    bool tracking;
    int axis, direction;
    double startX,startY,sampleX,speed,offset;
    DockPanel preview;
    Action activatePreview;

    void AttachTouchpad(){
        var handle=new WindowInteropHelper(launcher).Handle;
        try{
            if(RegisterTouchpadCapableWindow(handle,true))
                HwndSource.FromHwnd(handle).AddHook(PadMessage);
        }catch(EntryPointNotFoundException){} // Older Windows has no native pad input.
    }

    IntPtr PadMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        const int update=0x245,up=0x247;
        const uint inContact=4,canceled=0x8000;
        if(msg<update||msg>up||!launcher.IsVisible)return IntPtr.Zero;
        uint count=(uint)contacts.Length;
        if(!GetPointerFrameTouchpadInfo((uint)(wp.ToInt64()&65535),ref count,contacts)||count==0)
            return IntPtr.Zero;
        var a=contacts[0];
        if(editing||menuMotion.Closing||search.Text.Length!=0||count>2||
           ((a.flags|(count==2?contacts[1].flags:0))&canceled)!=0){
            CancelPan();
            return IntPtr.Zero;
        }
        if(tracking&&a.frame==frameId)return IntPtr.Zero;
        frameId=a.frame;
        if(count==2&&(a.flags&contacts[1].flags&inContact)!=0)
            TrackPan((a.x+contacts[1].x)*.5,(a.y+contacts[1].y)*.5,a.time);
        if(msg==up||count<2||(a.flags&contacts[1].flags&inContact)==0)
        {
            if(unchecked(a.time-sampleTime)>65)speed=0;
            FinishPan();
        }
        // Leave pointer dispatch intact for Windows vertical scrolling.
        return IntPtr.Zero;
    }

    void TrackPan(double x,double y,uint time){
        if(!tracking){
            tracking=true;
            startX=sampleX=x;startY=y;sampleTime=time;
            axis=0;speed=0;
            return;
        }
        double dx=x-startX,dy=y-startY;
        uint elapsed=unchecked(time-sampleTime);
        if(elapsed>=8){
            speed=(x-sampleX)/elapsed;
            sampleX=x;sampleTime=time;
        }
        // HIMETRIC coordinates are hundredths of a millimetre.
        if(axis==0&&Math.Max(Math.Abs(dx),Math.Abs(dy))>=100)
            axis=Math.Abs(dx)>Math.Abs(dy)*1.2?1:2;
        if(axis!=1||pages.ActualWidth<=0)return;
        int sign=-Math.Sign(dx);
        if(sign!=direction){
            ClearPreview();
            if(sign==0||view+sign<0||view+sign>=tabs.Length)return;
            direction=sign;
            PreparePreview();
        }
        if(preview==null)return;
        offset=Math.Max(-1,Math.Min(1,dx/4000))*pages.ActualWidth;
        double left=TabLeft(view);
        PositionMarker(left+(TabLeft(view+direction)-left)*Math.Abs(offset)/pages.ActualWidth);
        currentPage.RenderTransform=new TranslateTransform(offset,0);
        preview.RenderTransform=new TranslateTransform(offset+direction*pages.ActualWidth,0);
    }

    void PreparePreview(){
        // Build the adjacent page without changing the active controls or selection.
        var active=currentPage;
        bool ready=defaultPageReady;
        var oldNav=nav;var oldGrid=grid;var oldScroll=scroll;var oldMatch=firstMatch;
        AddPage();
        preview=currentPage;
        preview.IsHitTestVisible=false;
        view+=direction;
        Populate();
        var newNav=nav;var newGrid=grid;var newScroll=scroll;var newMatch=firstMatch;
        activatePreview=()=>{
            nav=newNav;grid=newGrid;scroll=newScroll;firstMatch=newMatch;
            defaultPageReady=view==0;
            HighlightView();
        };
        defaultPageReady=ready;
        view-=direction;
        currentPage=active;nav=oldNav;grid=oldGrid;scroll=oldScroll;firstMatch=oldMatch;
        HighlightView();
    }

    void FinishPan(){
        tracking=false;
        if(preview==null)return;
        bool commit=Math.Abs(offset)>=pages.ActualWidth*.25||-direction*speed>=12;
        var previous=currentPage;
        var next=preview;
        int sign=direction;
        double from=offset;
        preview=null;direction=0;offset=0;
        if(commit){
            view+=sign;
            currentPage=next;
            currentPage.IsHitTestVisible=true;
            activatePreview();
        }
        activatePreview=null;
        Settle(commit?previous:next,sign,from,commit,view);
    }

    void ClearPreview(){
        if(preview!=null){
            pages.Children.Remove(preview);
            currentPage.RenderTransform=Transform.Identity;
            PositionMarker(TabLeft(view));
            activatePreview=null;
        }
        preview=null;direction=0;offset=0;
    }
    void CancelPan(){
        tracking=false;
        ClearPreview();
    }

    void Settle(DockPanel departing,int sign,double from,bool commit,int targetView){
        departing.IsHitTestVisible=false;
        double width=sign*pages.ActualWidth;
        var duration=new Duration(TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?200:0));
        var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
        double start=tabOffset.X;
        double end=TabLeft(targetView);
        tabOffset.X=end;
        tabOffset.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(start,end,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
        var outgoing=new TranslateTransform();
        var incoming=new TranslateTransform();
        departing.RenderTransform=outgoing;
        currentPage.RenderTransform=incoming;
        var slide=new DoubleAnimation(commit?from:from+width,commit?-width:width,duration){EasingFunction=ease};
        slide.Completed+=(s,e)=>pages.Children.Remove(departing);
        outgoing.BeginAnimation(TranslateTransform.XProperty,slide);
        incoming.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(commit?from+width:from,0,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
    }
}
