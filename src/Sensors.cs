using System;
using System.IO;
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
    int cycles,gpuCycles;
    bool diskSelected;
    readonly object sampleLock=new object();
    readonly string[] cached={"—","—","—","—","—","—"};
    readonly bool[] pending=new bool[6];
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
    static string Board(){
        foreach(string ns in new[]{@"root\LibreHardwareMonitor",@"root\OpenHardwareMonitor"}){
            try{
                using(var query=new ManagementObjectSearcher(ns,"SELECT Name,Value FROM Sensor WHERE SensorType='Temperature'"))
                foreach(ManagementObject s in query.Get()){
                    string name=s["Name"].ToString().ToLowerInvariant();
                    if(name=="motherboard"||name=="mainboard"||name=="system"||name=="system 1"||name=="主板"){
                        double val=Convert.ToDouble(s["Value"]);
                        if(val>0&&val<150)return Math.Round(val)+"°C";
                    }
                }
            }catch{}
        }
        return "—";
    }
    const string ze=@"C:\Windows\System32\ze_loader.dll";
    [DllImport(ze)]static extern int zesInit(uint flags);
    [DllImport(ze)]static extern int zesDriverGet(ref uint count,[Out]IntPtr[] list);
    [DllImport(ze)]static extern int zesDeviceGet(IntPtr driver,ref uint count,[Out]IntPtr[] list);
    [DllImport(ze)]static extern int zesDeviceEnumTemperatureSensors(IntPtr device,ref uint count,[Out]IntPtr[] list);
    [DllImport(ze)]static extern int zesTemperatureGetProperties(IntPtr sensor,[In,Out]byte[] data);
    [DllImport(ze)]static extern int zesTemperatureGetState(IntPtr sensor,out double t);
    IntPtr gpu;
    static IntPtr FindGpu(){
        uint n=0;
        if(zesInit(0)!=0||zesDriverGet(ref n,null)!=0||n==0)return IntPtr.Zero;
        var drivers=new IntPtr[n];zesDriverGet(ref n,drivers);
        foreach(var driver in drivers){
            n=0;if(zesDeviceGet(driver,ref n,null)!=0||n==0)continue;
            var devices=new IntPtr[n];zesDeviceGet(driver,ref n,devices);
            foreach(var device in devices){
                n=0;if(zesDeviceEnumTemperatureSensors(device,ref n,null)!=0||n==0)continue;
                var sensors=new IntPtr[n];zesDeviceEnumTemperatureSensors(device,ref n,sensors);
                foreach(var sensor in sensors){
                    var data=new byte[128];data[0]=0x14;
                    if(zesTemperatureGetProperties(sensor,data)==0&&BitConverter.ToInt32(data,16)==1)return sensor;
                }
            }
        }
        return IntPtr.Zero;
    }
    string Gpu(){
        try{
            if(gpu==IntPtr.Zero&&gpuCycles++%30==0)gpu=FindGpu();
            double value;
            if(gpu!=IntPtr.Zero&&zesTemperatureGetState(gpu,out value)==0&&value>0&&value<150)return Math.Round(value)+"°C";
            gpu=IntPtr.Zero;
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
        bool readBoard;
        lock(sampleLock)readBoard=cycles%(cached[4]=="—"?30:3)==0;
        if(readBoard)Refresh(4,Board);
        Refresh(5,Gpu);
        cycles++;
        lock(sampleLock){
            cached[0]=Cpu();cached[1]=Memory();
            return (string[])cached.Clone();
        }
    }
}
