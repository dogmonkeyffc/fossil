using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms=System.Windows.Forms;

partial class Bar {
    readonly string homeFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GrantDock.home");
    List<string> homePins=new List<string>();
    void LoadHomePins(){
        try{
            if(File.Exists(homeFile))
                homePins=File.ReadAllLines(homeFile).Where(p=>!String.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            else {
                const string legacy=@"C:\Users\guangtuan.zhuang\Documents\需求\sine";
                if(Directory.Exists(legacy))homePins.Add(legacy);
            }
        }catch(Exception ex){MessageBox.Show(ex.Message,"无法读取首页设置");}
    }
    Entry HomeApp(string path){
        return catalog.Find(a=>String.Equals(a.path,path,StringComparison.OrdinalIgnoreCase));
    }
    string HomeName(string path){
        var app=HomeApp(path);
        if(app!=null)return app.name;
        var name=Path.GetFileName(path);
        return String.IsNullOrEmpty(name)?path:name;
    }
    void ShowHomePins(){
        if(homePins.Count==0)grid.Children.Add(Caption("暂无固定项",14));
        foreach(var path in homePins){
            var app=HomeApp(path);
            if(app!=null){AppRow(app,false);continue;}
            var icon=IconFor(path,64);
            UIElement art=icon==null?(UIElement)Glyph("\uE8B7",48):new Image{Source=icon};
            AddRow(HomeName(path),art,()=>Launch(path),null,false);
            ((Button)grid.Children[grid.Children.Count-1]).ToolTip=path;
        }
    }
    void ShowSettings(){
        if(editing)return;
        if(launcher==null)CreateMenu();
        var area=SystemParameters.WorkArea;
        Border panel;
        using(var stream=typeof(Bar).Assembly.GetManifestResourceStream("HomePins.xaml"))
            panel=(Border)System.Windows.Markup.XamlReader.Load(stream);
        panel.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=
            ((Border)launcher.Content).FindResource(typeof(System.Windows.Controls.Primitives.ScrollBar));
        var dialog=new Window{Owner=this,Title="Dock 设置",Content=panel,
            Width=Math.Min(752,area.Width),Height=Math.Min(610,area.Height),
            WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            WindowStartupLocation=WindowStartupLocation.Manual,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize};
        ((DockPanel)panel.FindName("header")).MouseLeftButtonDown+=(s,e)=>dialog.DragMove();
        var draft=new List<string>(homePins);
        var filter=(TextBox)panel.FindName("filter");
        var apps=(ListBox)panel.FindName("apps");
        var pins=(ListBox)panel.FindName("pins");
        Func<string,Button> button=id=>(Button)panel.FindName(id);
        dialog.Left=area.Left+(area.Width-dialog.Width)/2;
        dialog.Top=area.Top+(area.Height-dialog.Height)/2;
        bool quit=false;
        var host=(StackPanel)panel.FindName("trayHost");
        var sections=new[]{"general","home","trayPage"};
        var tabs=new[]{"generalTab","homeTab","trayTab"};
        Action<int> select=index=>{
            for(int i=0;i<sections.Length;i++){
                ((FrameworkElement)panel.FindName(sections[i])).Visibility=i==index?Visibility.Visible:Visibility.Collapsed;
                button(tabs[i]).Background=i==index?Ink("39485E"):Brushes.Transparent;
                button(tabs[i]).Foreground=i==index?Ink("B9DEFF"):Ink("C3CBD8");
            }
            if(index==2&&host.Children.Count==0)TrayPanel(host,true,true);
            if(index==1)filter.Focus();
        };
        for(int i=0;i<tabs.Length;i++){int index=i;button(tabs[i]).Click+=(s,e)=>select(index);}
        button("manage").Click+=(s,e)=>select(1);
        button("quit").Click+=(s,e)=>{quit=true;dialog.Close();};
        Action sync=()=>{
            ((TextBlock)panel.FindName("percent")).Text=percent+"%";
            button("minus").IsEnabled=percent>60;
            button("plus").IsEnabled=percent<150;
            bool on=hook!=IntPtr.Zero;
            button("win").Content=on?"已开启":"已关闭";
            button("win").Background=Ink(on?"96CEFF":"454B59");
            button("win").Foreground=Ink(on?"132941":"F4F6FC");
            ((TextBlock)panel.FindName("summary")).Text="已固定 "+homePins.Count+" 项，管理应用、文件和文件夹";
        };
        button("minus").Click+=(s,e)=>{ChangeSize(percent-10);sync();};
        button("plus").Click+=(s,e)=>{ChangeSize(percent+10);sync();};
        button("win").Click+=(s,e)=>{SetWinEnabled(hook==IntPtr.Zero);sync();};
        sync();select(0);
        Func<Entry,string,ListBoxItem> rowFor=(entry,target)=>{
            var line=new DockPanel();
            var icon=entry!=null?entry.image:IconFor(target,48);
            FrameworkElement art=icon!=null?(FrameworkElement)new Image{Source=icon}:Glyph("\uE71D",17);
            art.Width=art.Height=24;art.Margin=new Thickness(0,0,12,0);
            line.Children.Add(art);
            var title=Caption(entry!=null?entry.name:HomeName(target),13);
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            line.Children.Add(title);
            return new ListBoxItem{Content=line,Tag=target,ToolTip=target};
        };
        Action controls=()=>{
            int index=pins.SelectedIndex;
            button("up").IsEnabled=index>0;
            button("down").IsEnabled=index>=0&&index<draft.Count-1;
            button("remove").IsEnabled=index>=0;
            button("add").IsEnabled=apps.SelectedIndex>=0;
        };
        pins.SelectionChanged+=(s,e)=>controls();
        apps.SelectionChanged+=(s,e)=>controls();
        Action<int> refresh=index=>{
            pins.Items.Clear();
            foreach(var path in draft)pins.Items.Add(rowFor(HomeApp(path),path));
            ((TextBlock)panel.FindName("count")).Text=draft.Count.ToString();
            ((StackPanel)panel.FindName("empty")).Visibility=draft.Count==0?Visibility.Visible:Visibility.Collapsed;
            controls();
            pins.SelectedIndex=Math.Min(index,draft.Count-1);
            if(pins.SelectedItem!=null)pins.ScrollIntoView(pins.SelectedItem);
        };
        Action<string> add=path=>{
            int i=draft.FindIndex(p=>String.Equals(p,path,StringComparison.OrdinalIgnoreCase));
            if(i<0){i=draft.Count;draft.Add(path);}
            refresh(i);
        };
        Action updateApps=()=>{
            ((TextBlock)panel.FindName("hint")).Visibility=filter.Text.Length==0?Visibility.Visible:Visibility.Hidden;
            apps.Items.Clear();
            foreach(var app in Results(filter.Text.Trim()))
                apps.Items.Add(rowFor(app,app.path));
            ((TextBlock)panel.FindName("noApps")).Visibility=apps.Items.Count==0?Visibility.Visible:Visibility.Hidden;
            if(apps.Items.Count>0)apps.SelectedIndex=0;
        };
        filter.TextChanged+=(s,e)=>updateApps();
        Action addApp=()=>{var row=apps.SelectedItem as ListBoxItem;if(row!=null)add((string)row.Tag);};
        button("add").Click+=(s,e)=>addApp();
        filter.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){addApp();e.Handled=true;}};
        button("file").Click+=(s,e)=>{
            var picker=new Microsoft.Win32.OpenFileDialog{Multiselect=true,DereferenceLinks=false};
            if(picker.ShowDialog(dialog)==true)foreach(var path in picker.FileNames)add(path);
        };
        button("folder").Click+=(s,e)=>{
            using(var picker=new Forms.FolderBrowserDialog{ShowNewFolderButton=false})
                if(picker.ShowDialog()==Forms.DialogResult.OK)add(picker.SelectedPath);
        };
        Action<int> move=delta=>{
            int i=pins.SelectedIndex,j=i+delta;
            if(i<0||j<0||j>=draft.Count)return;
            string path=draft[i];draft.RemoveAt(i);
            if(delta!=0)draft.Insert(j,path);
            refresh(j);
        };
        button("up").Click+=(s,e)=>move(-1);
        button("down").Click+=(s,e)=>move(1);
        button("remove").Click+=(s,e)=>move(0);
        button("save").Click+=(s,e)=>{
            try{
                string temp=homeFile+".tmp";
                File.WriteAllLines(temp,draft);
                if(File.Exists(homeFile))File.Replace(temp,homeFile,null);
                else File.Move(temp,homeFile);
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message,"无法保存首页设置");return;}
            homePins=draft;
            dialog.DialogResult=true;
        };
        updateApps();refresh(0);

        editing=true;
        try{if(dialog.ShowDialog()==true)RefreshCatalogView();}
        finally{editing=false;}
        if(quit)Close();
    }
}
