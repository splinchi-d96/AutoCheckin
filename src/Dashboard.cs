using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Diagnostics;

internal class Dashboard {
    internal readonly Window window;
    internal readonly Border[] cards=new Border[2];
    readonly ComboBox choice;
    readonly bool auto;
    bool busy, closed, firstAuto;
    int active=-1;
    string day=Assistant.Day;
    DispatcherTimer tick, close;
    internal T Item<T>(string key) where T:class {return (T)window.FindName(key);}
    static object Load(string name) {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(stream);
    }
    static Brush Color(string hex) {return (Brush)new BrushConverter().ConvertFromString(hex);}
    internal Dashboard(bool scheduled, bool testing=false) {
        auto=scheduled;firstAuto=scheduled;
        window=(Window)Load("Home.xaml");
        window.MaxHeight=SystemParameters.WorkArea.Height-24;
        window.Icon=DrawingImage.ParseIcon();
        for(int i=0;i<2;i++) {
            int platform=i;
            var card=cards[i]=(Border)Load("Card.xaml");
            Item<StackPanel>("Cards").Children.Add(card);
            ((TextBlock)card.FindName("Product")).Text=Assistant.names[i];
            ((TextBlock)card.FindName("Hint")).Text=i==0?"头像 → Buddy 加油站":"头像 → 每日签到";
            ((Button)card.FindName("Mark")).Click+=(s,e)=>Mark(platform);
        }
        choice=Item<ComboBox>("Choice");
        choice.SelectedIndex=Math.Max(0,Array.IndexOf(Assistant.modes,Assistant.Read("auto-click")));
        choice.SelectionChanged+=(s,e)=> {
            Assistant.Write("auto-click",Assistant.modes[choice.SelectedIndex]);
            Render("领取方式已保存。");
        };
        Item<Button>("RunNow").Click+=async(s,e)=>await Run("normal");
        Item<Button>("Once").Click+=async(s,e)=>await Run("both");
        Item<Button>("Refresh").Click+=async(s,e)=>await Run("check");
        Item<Button>("Install").Click+=(s,e)=>Configure(false);
        Item<Button>("Remove").Click+=(s,e)=>Configure(true);
        Item<Button>("Path0").Click+=(s,e)=>ChooseClient(0);
        Item<Button>("Path1").Click+=(s,e)=>ChooseClient(1);
        Item<Button>("Detect").Click+=(s,e)=>{
            foreach(string id in Assistant.ids) Assistant.Write("path-"+id,"");
            Timing(); Render("已恢复自动查找。");
        };
        Item<Expander>("More").Expanded+=(s,e)=>{Timing(); if(close!=null)close.Stop();};
        window.Closed+=(s,e)=>{closed=true;if(tick!=null)tick.Stop();if(close!=null)close.Stop();};
        window.Closing+=(s,e)=>{if(busy && active>=0 && auto){e.Cancel=true;window.WindowState=WindowState.Minimized;}};
        if(!testing) window.ContentRendered+=FirstView;
        Render(null);
    }
    async void FirstView(object sender, EventArgs e) {
        window.ContentRendered-=FirstView;
        tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
        tick.Tick+=(s,a)=>{if(!busy && day!=Assistant.Day){day=Assistant.Day;Render(null);}};
        tick.Start();
        if(auto) {
            await Run("normal");
            if(!closed && !Item<Expander>("More").IsExpanded) {
                close=new DispatcherTimer{Interval=TimeSpan.FromMinutes(5)};
                close.Tick+=(s,a)=>{if(!busy)window.Close();};
                close.Start();
            }
        } else if(Process.GetProcessesByName("WorkBuddy-app").Length>0 || Process.GetProcessesByName("Trae CN").Length>0) {
            await Run("peek");
        }
    }
    void Timing() {
        for(int i=0;i<2;i++) {
            string client=ClientPaths.Find(i);
            var pathButton=Item<Button>("Path"+i);
            pathButton.Content=Assistant.names[i]+(client==null?" · 选择":" · 已找到");
            pathButton.ToolTip=client??"选择已安装的 "+ClientPaths.FileName(i);
        }
        string status=Assistant.Read("auto-status");
        Item<TextBlock>("Timing").TextWrapping=TextWrapping.Wrap;
        Item<TextBlock>("Timing").Text=Assistant.Scheduled()?"已开启 · 登录或解锁后检查签到\n"+(status==""?"暂无新版运行记录":"最近自动运行  "+status):"每日任务未启用";
    }
    void ChooseClient(int index) {
        var dialog=new Microsoft.Win32.OpenFileDialog {
            Title="选择可信的 "+ClientPaths.FileName(index),
            Filter=Assistant.names[index]+"|"+ClientPaths.FileName(index),
            CheckFileExists=true, Multiselect=false
        };
        if(dialog.ShowDialog(window)!=true) return;
        string path=ClientPaths.Validate(index,dialog.FileName);
        if(path==null) {
            MessageBox.Show(window,"请选择本机固定磁盘上的 "+ClientPaths.FileName(index),"程序位置无效");
            return;
        }
        Assistant.Write("path-"+Assistant.ids[index],path);
        Timing(); Render("已保存客户端位置。");
    }
    void Configure(bool remove) {
        if(remove && MessageBox.Show(window,"停止每日运行并保留本机设置？","卸载每日任务",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
        Assistant.Schedule(remove); Timing(); Render(remove?"每日任务已卸载。":"每日任务已更新。");
    }
    internal void Mark(int i) {
        if(busy) return;
        if(day!=Assistant.Day) {day=Assistant.Day;Render("日期已改变，请核对今天的签到情况。");return;}
        string source=Assistant.ConfirmedBy(i,day);
        if(source=="客户端确认") return;
        bool undo=source=="手动确认";
        Assistant.Write("checked-"+Assistant.ids[i],undo?"":day+"|manual");
        Render(undo?"已撤销手动标记。":"已记为手动确认，今天将跳过此平台。");
    }
    internal void Render(string note) {
        Item<TextBlock>("Day").Text=DateTime.Now.ToString("M 月 d 日");
        int done=0;
        for(int i=0;i<2;i++) {
            var card=cards[i];
            int code=Assistant.Code(i,day);
            string source=Assistant.ConfirmedBy(i,day);
            bool ok=source!="";
            if(ok) done++;
            bool checking=active==i;
            TextBlock label=(TextBlock)card.FindName("State");
            label.Text=ok?"✓ 今日已签到":checking?"检查中…":code==19?"可以签到":code==15?"需要登录":code==ClientMenu.NotForeground?"未在前台":"待确认";
            label.Foreground=Color(ok?"#006553":checking?"#2456A1":"#88500D");
            ((Border)card.FindName("Badge")).Background=Color(ok?"#DDF5EB":checking?"#E5EFFC":"#FFF1D7");
            ((TextBlock)card.FindName("Detail")).Text=ok?source+" · 今天不会重复领取":checking?"正在核对客户端状态，请稍候。":Assistant.Detail(code);
            var mark=(Button)card.FindName("Mark");
            mark.Content=ok?"撤销标记":"我已签到";
            mark.Visibility=source=="客户端确认"?Visibility.Collapsed:Visibility.Visible;
            mark.IsEnabled=!busy;
        }
        bool all=done==2;
        Item<TextBlock>("Count").Text=all?"2 / 2  ·  今天已全部签到":done+" / 2  ·  已确认";
        Item<ProgressBar>("Bar").Value=done;
        Item<TextBlock>("Note").Text=all?"今天无需再操作，明天将重新检查。":note??"「检查状态」不会领取积分。已手动领过，可点对应的「我已签到」。";
        foreach(string key in new[]{"Refresh","RunNow","Once"}) Item<Button>(key).IsEnabled=!busy&&!all;
        choice.IsEnabled=!busy;
        foreach(string key in new[]{"Path0","Path1","Detect"}) Item<Button>(key).IsEnabled=!busy;
        bool canClick=choice.SelectedIndex==3 || (choice.SelectedIndex>0 && Assistant.ConfirmedBy(choice.SelectedIndex-1,day)=="");
        Item<Button>("RunNow").Content=all?"今日已完成":busy?"正在检查…":!canClick?"打开客户端":done==1?"尝试领取剩余积分":"立即尝试领取";
    }
    internal async Task Run(string mode) {
        if(busy) return;
        day=Assistant.Day;
        bool peek=mode=="peek";
        string options=mode=="both"?"Both":Assistant.modes[choice.SelectedIndex];
        FileStream guard;
        try {guard=File.Open(Path.Combine(Assistant.folder,"running.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException) {
            if(auto) Assistant.AutoNote("另一窗口正在检查，本次已跳过。");
            Render("另一窗口正在处理，请稍后再检查。");return;
        }
        using(guard) {
            busy=true;
            bool scheduledRun=firstAuto && mode=="normal";
            firstAuto=false;
            string summary="";
            try {
                for(int i=0;i<2 && !closed && day==Assistant.Day;i++) {
                    if(Assistant.ConfirmedBy(i,day)!="")continue;
                    if(scheduledRun) {
                        if(!Assistant.Pending(i,day,options,DateTime.Now))continue;
                        Assistant.BeginAuto(i,day,DateTime.Now);
                        Assistant.AutoNote("正在检查 "+Assistant.names[i]);
                    }
                    bool enabled=options=="Both"||options==Assistant.ids[i];
                    string action=peek?"peek":mode=="check"?"check":enabled?"claim":"open";
                    if(peek && Process.GetProcessesByName(i==0?"WorkBuddy-app":"Trae CN").Length==0) continue;
                    active=i;
                    Render(peek?"正在读取已打开页面，不会点击领取。":mode=="check"?"将切到客户端检查状态，不会提交签到。":"将依次切到客户端，请稍候再切换窗口或账号。");
                    int code=await Task.Run(()=>Assistant.Work(i,action,day));
                    if(!peek || code==11 || code==19 || code==15) Assistant.Record(i,day,code);
                    if(scheduledRun) summary+=Assistant.names[i]+" "+(code==11||code==13?"已签到":code==20?"已提醒":code==15?"需要登录":code==18?"检查超时":code==10?"未找到按钮":code==21?"无法读取页面":code==ClientMenu.MissingAgent?"未打开 Agent":code==ClientMenu.NotForeground?"未在前台":"待核对")+"  ";
                }
                if(scheduledRun) {
                    Assistant.AutoNote(summary==""?"未发现待处理的平台。":summary);
                    if(!closed && window.WindowState!=WindowState.Minimized) {
                        window.Topmost=true;window.Topmost=false;
                    }
                }
                if(!closed && day==Assistant.Day && !peek && mode!="check") Assistant.Write("last-reminder",day);
            } finally {
                busy=false;active=-1;day=Assistant.Day;
                if(!closed) Render(null);
            }
        }
    }
}

internal static class DrawingImage {
    internal static ImageSource ParseIcon() {
        var g=new DrawingGroup();
        using(var d=g.Open()) {
            d.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0,109,99)),null,new Rect(0,0,32,32),7,7);
            var pen=new Pen(Brushes.White,3.6){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            d.DrawLine(pen,new Point(8,16),new Point(14,22));
            d.DrawLine(pen,new Point(14,22),new Point(24,10));
        }
        return new System.Windows.Media.DrawingImage(g);
    }
}
