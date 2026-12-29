using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Controls;

partial class Bar {
    readonly TextBlock connection=Symbol("\uE774"),sound=Symbol("\uE767");
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class Devices {}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Enumerator {
        void EnumAudioEndpoints(int flow,int mask,out IntPtr list);
        void GetDefaultAudioEndpoint(int flow,int role,out Endpoint endpoint);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Endpoint {
        void Activate(ref Guid id,uint ctx,IntPtr args,[MarshalAs(UnmanagedType.Interface)]out Volume volume);
    }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Volume {
        void Register(IntPtr callback);
        void Unregister(IntPtr callback);
        void Channels(out uint count);
        void SetLevel(float value,IntPtr ctx);
        void SetScalar(float value,IntPtr ctx);
        void Level(out float level);
        void Scalar(out float level);
        void SetChannel(uint ch,float value,IntPtr ctx);
        void SetChannelScalar(uint ch,float value,IntPtr ctx);
        void Channel(uint ch,out float value);
        void ChannelScalar(uint ch,out float value);
        void SetMute(int value,IntPtr ctx);
        void GetMute(out int value);
    }
    static string Speaker(){
        Enumerator devices=null;
        Endpoint endpoint=null;
        Volume volume=null;
        try{
            devices=(Enumerator)new Devices();
            devices.GetDefaultAudioEndpoint(0,0,out endpoint);
            var id=typeof(Volume).GUID;
            endpoint.Activate(ref id,23,IntPtr.Zero,out volume);
            int muted;float level;
            volume.GetMute(out muted);volume.Scalar(out level);
            return muted!=0||level==0?"\uE74F":level<.34?"\uE993":level<.67?"\uE994":"\uE995";
        }catch{return "\uE767";}
        finally{
            if(volume!=null)Marshal.ReleaseComObject(volume);
            if(endpoint!=null)Marshal.ReleaseComObject(endpoint);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
    }
    static string Connection(){
        try{
            foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()){
                if(adapter.OperationalStatus!=OperationalStatus.Up||adapter.GetIPProperties().GatewayAddresses.Count==0)continue;
                if(adapter.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)return "\uE701";
                if(adapter.NetworkInterfaceType==NetworkInterfaceType.Ethernet)return "\uE839";
            }
        }catch{}
        return "\uE774";
    }
}
