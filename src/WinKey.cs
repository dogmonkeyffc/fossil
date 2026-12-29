using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

partial class Bar {
    delegate IntPtr KeyProc(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id,KeyProc proc,IntPtr module,uint thread);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr msg,IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
    KeyProc keyProc;
    IntPtr hook;
    int heldWin;
    bool combo,centerKey;
    readonly string disabledFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GrantDock.win-off");

    void ConfigureWin(bool enable){
        if(enable && hook==IntPtr.Zero){
            keyProc=OnKey;
            hook=SetWindowsHookEx(13,keyProc,GetModuleHandle(null),0);
            if(hook==IntPtr.Zero)MessageBox.Show("无法接管 Win 键，仍可点击 Dock 的开始按钮。");
        }else if(!enable && hook!=IntPtr.Zero){
            UnhookWindowsHookEx(hook);
            hook=IntPtr.Zero;
            heldWin=0;
        }
    }
    void AddWinSetting(ContextMenu menu){
        var option=new MenuItem{Header="接管 Win 开始菜单和 Win+A 控制中心"};
        menu.Opened+=(s,e)=>option.IsChecked=hook!=IntPtr.Zero;
        option.Click+=(s,e)=>{
            ConfigureWin(hook==IntPtr.Zero);
            try{
                if(hook==IntPtr.Zero)File.WriteAllText(disabledFile,"off");
                else File.Delete(disabledFile);
            }catch(Exception ex){MessageBox.Show(ex.Message);}
        };
        menu.Items.Add(option);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct KeyInput {
        public uint type;
        public KeyboardUnion payload;
    }
    [StructLayout(LayoutKind.Explicit)]
    struct KeyboardUnion {
        [FieldOffset(0)] public KeyPayload keyboard;
        [FieldOffset(0)] public MousePayload mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MousePayload {
        public int x,y;
        public uint data,flags,time;
        public UIntPtr extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct KeyPayload {
        public ushort vk,scan;
        public uint flags,time;
        public UIntPtr extra;

    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,KeyInput[] inputs,int size);
    static bool ReleaseWin(int vk){
        // Release the modifier inside a Ctrl chord so Explorer never sees a bare Win-up.
        var keys=new[]{
            new KeyInput{type=1,payload=new KeyboardUnion{keyboard=new KeyPayload{vk=0xA2,scan=0x1D}}},
            new KeyInput{type=1,payload=new KeyboardUnion{keyboard=new KeyPayload{vk=(ushort)vk,scan=(ushort)(vk==91?0x5B:0x5C),flags=3}}},
            new KeyInput{type=1,payload=new KeyboardUnion{keyboard=new KeyPayload{vk=0xA2,scan=0x1D,flags=2}}}
        };
        uint sent=SendInput(3,keys,Marshal.SizeOf(typeof(KeyInput)));
        if(sent>0&&sent<3)keybd_event(0xA2,0x1D,2,UIntPtr.Zero);
        return sent>=2;
    }
    bool interceptedA;

    IntPtr OnKey(int code,IntPtr msg,IntPtr data){
        if(code>=0 && (Marshal.ReadInt32(data,8)&16)==0){
            int vk=Marshal.ReadInt32(data);
            bool down=msg.ToInt32()==256||msg.ToInt32()==260;
            if(vk==65){
                if(centerKey){
                    if(!down)centerKey=false;
                    return new IntPtr(1);
                }
                if(down&&heldWin!=0&&!combo&&!closed){
                    centerKey=true;combo=true;interceptedA=true;
                    Dispatcher.BeginInvoke(new Action(()=>TogglePanel(false)));
                    return new IntPtr(1);
                }
            }
            if(vk==91||vk==92){
                if(down && heldWin==0){
                    heldWin=vk;
                    combo=GetAsyncKeyState(16)<0||GetAsyncKeyState(17)<0||GetAsyncKeyState(18)<0;
                    interceptedA=false;
                }else if(vk!=heldWin)combo=true;
                else if(!down){
                    heldWin=0;
                    if((!combo||interceptedA)&&!closed&&GetAsyncKeyState(17)>=0&&ReleaseWin(vk)){
                        if(!combo)Dispatcher.BeginInvoke(new Action(ToggleLauncher));
                        interceptedA=false;
                        return new IntPtr(1);
                    }
                }
            }else if(heldWin!=0 && down){combo=true;interceptedA=false;}
        }
        return CallNextHookEx(hook,code,msg,data);
    }
}



