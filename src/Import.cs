using System;
using System.Reflection;
using System.Runtime.InteropServices;
class Import:ITypeLibImporterNotifySink {
 [DllImport("oleaut32.dll",CharSet=CharSet.Unicode,PreserveSig=false)] static extern void LoadTypeLib(string path,[MarshalAs(UnmanagedType.Interface)]out object result);
 public Assembly ResolveRef(object lib){return null;}
 public void ReportEvent(ImporterEventKind kind,int code,string msg){}
 static void Main(){try{Run();}catch(Exception ex){Console.WriteLine(ex.GetType()+" "+ex.Message);}} static void Run(){
 object lib;LoadTypeLib(Environment.SystemDirectory+@"\UIAutomationCore.dll",out lib);
 var a=new TypeLibConverter().ConvertTypeLibToAssembly(lib,"TrayInterop.dll",TypeLibImporterFlags.None,new Import(),null,null,"ShellUI",null);
 a.Save("TrayInterop.dll");
 foreach(var t in a.GetTypes())if(t.Name=="IUIAutomationElement3"||t.Name=="CUIAutomation")Console.WriteLine(t);
 }
}

