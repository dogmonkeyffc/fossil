using System;
using System.Threading;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed class Sensors {
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(byte[] data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sa,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool DeviceIoControl(SafeFileHandle handle,uint code,byte[] query,int length,[Out]byte[] buffer,int size,out int returned,IntPtr overlapped);
    long idle,total;
    volatile int disk;
    bool diskSelected;
    readonly object sampleLock=new object();
    readonly string[] cached={"—","—","—","—"};
    readonly bool[] pending=new bool[4];
    public Sensors(){
        Cpu();
    }
    void SelectDisk(){
        if(diskSelected)return;
        diskSelected=true;
        try{
            using(var query=new ManagementObjectSearcher("SELECT Index,Model FROM Win32_DiskDrive"))
            foreach(ManagementObject drive in query.Get()){
                int index=Convert.ToInt32(drive["Index"]);
                disk=index;
                if(drive["Model"].ToString().Contains("KIOXIA-EXCERIA G2 SSD"))break;
            }
        }catch{}
    }
    string Cpu(){
        long i,k,u;
        if(!GetSystemTimes(out i,out k,out u))return "—";
        long elapsed=k+u-total,free=i-idle;
        idle=i;total=k+u;
        return elapsed<=0?"—":Math.Round(100.0*(elapsed-free)/elapsed)+"%";
    }
    string Memory(){
        var data=new byte[64];data[0]=64;
        return GlobalMemoryStatusEx(data)?BitConverter.ToUInt32(data,4)+"%":"—";
    }
    string DiskTemp(){
        SelectDisk();
        using(var h=CreateFile(@"\\.\PhysicalDrive"+disk,0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
            if(h.IsInvalid)return "—";
            byte[] query=new byte[12],buf=new byte[1024];query[0]=52;
            int n;
            if(DeviceIoControl(h,0x2d1400,query,12,buf,buf.Length,out n,IntPtr.Zero)&&n>=28&&BitConverter.ToUInt16(buf,12)>0){
                int t=BitConverter.ToInt16(buf,26);
                if(t>0&&t<150)return t+"°C";
            }
        }
        return "—";
    }
    string Busy(){
        try{
            using(var query=new ManagementObjectSearcher("SELECT Name,PercentIdleTime FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk"))
            foreach(ManagementObject d in query.Get()){
                if(d["Name"].ToString().Split(' ')[0]==disk.ToString()&&d["PercentIdleTime"]!=null)
                    return Math.Max(0,100-Convert.ToInt32(d["PercentIdleTime"]))+"%";
            }
        }catch{}
        return "—";
    }
    void Refresh(int index,Func<string> read){
        lock(sampleLock){
            if(pending[index])return;
            pending[index]=true;
        }
        ThreadPool.QueueUserWorkItem(delegate{
            string value="—";
            try{value=read();}catch(Exception){}
            finally{
                lock(sampleLock){cached[index]=value;pending[index]=false;}
            }
        });
    }
    public string[] Read(){
        // Slow or stuck hardware providers must not hold up the other readings.
        Refresh(2,DiskTemp);
        Refresh(3,Busy);
        lock(sampleLock){
            cached[0]=Cpu();cached[1]=Memory();
            return (string[])cached.Clone();
        }
    }
}
