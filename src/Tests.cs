using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Tests {
    static void Expect(bool value,string name) {if(!value)throw new Exception(name);}
    internal static int Run() {
        string store=Assistant.folder=Path.Combine(Path.GetTempPath(),"SignTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(store);
        string day=Assistant.Day;
        try {
            var app=new Application();
            string sample=Path.Combine(store,"Trae CN.exe");
            File.WriteAllText(sample,"");
            Expect(ClientPaths.Validate(1,"\""+sample+"\",0")==sample,"registry icon with comma");
            Expect(ClientPaths.Validate(0,sample)==null,"wrong application");
            Expect(ClientPaths.Validate(1,sample+" --test")==null,"parameters rejected");
            Expect(ClientPaths.Validate(1,"Trae CN.exe")==null,"relative path rejected");
            Expect(ClientPaths.Validate(1,@"\\server\share\Trae CN.exe")==null,"network share rejected");
            Assistant.Write("path-Trae",sample);
            Expect(ClientPaths.Find(1)==sample,"manual path");
            File.Delete(sample);
            Expect(ClientPaths.Find(1)==null,"stale path");
            var now=DateTime.Now;
            Assistant.Write("last-reminder",day);
            Assistant.Record(0,day,18);
            Expect(Assistant.Pending(0,day,"Both",now),"failed reminder is not a completed claim");
            Assistant.BeginAuto(0,day,now);
            Expect(!Assistant.Pending(0,day,"Both",now.AddMinutes(1)),"unlock cooldown");
            Expect(Assistant.Pending(0,day,"Both",now.AddMinutes(11)),"second chance");
            Assistant.Record(0,day,ClientMenu.NotForeground);
            Expect(Assistant.Pending(0,day,"Both",now.AddMinutes(11)) && Assistant.Read(Assistant.AttemptKey(0))=="","focus failure can retry");
            Expect(ClientMenu.NeedsFocus(false,0) && ClientMenu.NeedsFocus(false,2) &&
                   !ClientMenu.NeedsFocus(true,0) && !ClientMenu.NeedsFocus(false,3),"no activation on peek or receipt");
            var guard=new ClientMenu.FocusGuard();
            Expect(!guard.Prepare(IntPtr.Zero,0,s=>{}) && !ClientMenu.InFront(IntPtr.Zero),"no missing target");
            Expect(guard.Begin(7) && guard.Begin(7) && guard.Begin(7) && !guard.Begin(7),"three attempts across all steps");
            Expect(!guard.Sample(true,0) && !guard.Sample(true,690) && !guard.Sample(false,695) &&
                   !guard.Sample(true,700) && !guard.Sample(true,1399) && guard.Sample(true,1400),"stable foreground after interruption");
            guard.Lost();
            Expect(!guard.Ready,"discard stale snapshot after focus loss");
            var interrupted=new ClientMenu.FocusGuard();
            Expect(interrupted.Begin(8) && !interrupted.Begin(9) && !interrupted.Begin(null),"respect new input");
            Expect(ClientMenu.StartupDelay(2)==20 && ClientMenu.StartupDelay(21)==9 &&
                   ClientMenu.StartupDelay(30)==0 && ClientMenu.StartupDelay(5000)==0,"only wait for a fresh desktop");
            string resultText;
            Expect(!ClientMenu.ReadWithin(()=>{System.Threading.Thread.Sleep(150);return "late";},20,out resultText) &&
                   resultText==null,"discard slow read");
            Expect(ClientMenu.ReadWithin(()=>"ok",1000,out resultText) && resultText=="ok","recover from slow read");
            string trace=Path.Combine(store,"window-trace.log");
            File.WriteAllText(trace,new string('a',128*1024));
            Assistant.Trace(0,"前台已稳定");
            Expect(File.Exists(trace+".1") && File.ReadAllText(trace).Contains("[WorkBuddy] 前台已稳定"),"trace rotation");
            Expect(!Assistant.Pending(0,day,"Off",now.AddMinutes(11)),"remind once");
            Assistant.BeginAuto(0,day,now.AddMinutes(11));
            Expect(!Assistant.Pending(0,day,"Both",now.AddHours(1)),"retry cap");
            Expect(Assistant.Pending(0,now.AddDays(1).ToString("yyyy-MM-dd"),"Both",now.AddDays(1)),"next day");
            Expect(Assistant.Pending(1,day,"Both",now),"independent schedule");
            Expect(ClientMenu.IsAgentWindow("Chrome_WidgetWin_1","TRAE CN - Agent"),"TRAE Agent");
            const string appPath="/resources/app/out/vs/code/electron-browser/solo/solo-lite.html";
            Expect(ClientMenu.IsAgentDocument("vscode-file://vscode-app/c:/App"+appPath) &&
                   !ClientMenu.IsAgentDocument("https://example.org"+appPath) &&
                   !ClientMenu.IsAgentDocument("vscode-file://vscode-app/c:/App"+appPath.Replace("/solo/","/workbench/")) &&
                   !ClientMenu.IsAgentDocument(null),"Agent task document only");
            string marker=Path.Combine(store,Assistant.AttemptKey(0)+".txt");
            Expect(!DailyClaim.Reserve(marker,day,()=>false) && File.ReadAllText(marker)=="","lost focus before first click");
            File.WriteAllText(marker,"2001-01-01");
            Expect(!DailyClaim.Reserve(marker,day,()=>false) && File.ReadAllText(marker)=="2001-01-01","preserve prior day");
            Expect(!ClientMenu.IsAgentWindow("Chrome_WidgetWin_1","TRAE CN") &&
                   !ClientMenu.IsAgentWindow("Chrome_WidgetWin_1","project - TRAE CN") &&
                   !ClientMenu.IsAgentWindow("Chrome_WidgetWin_1","TRAE CN - IDE") &&
                   !ClientMenu.IsAgentWindow("Chrome_WidgetWin_1","TRAE CN - Agent - project") &&
                   !ClientMenu.IsAgentWindow("Other","TRAE CN - Agent"),"reject IDE and launcher");
            Assistant.Record(1,day,ClientMenu.MissingAgent);
            Assistant.BeginAuto(1,day,now.AddMinutes(-11));
            Expect(Assistant.Pending(1,day,"Both",now),"retry when Agent was missing");
            File.Delete(Path.Combine(store,"auto-run-Trae.txt"));
            var panel=new Dashboard(false,true);
            Assistant.Write("auto-click","Both");
            panel.Item<ComboBox>("Choice").SelectedIndex=2;
            Expect(Assistant.Read("auto-click")=="Trae","save setting");
            panel.Item<ComboBox>("Choice").SelectedIndex=3;
            Assistant.Write("attempt-Trae",day);
            Expect(Assistant.Pending(1,day,"Both",now),"opening the menu is not submission");
            Assistant.Write(Assistant.AttemptKey(1),day);
            Expect(!Assistant.Pending(1,day,"Both",now),"no duplicate after submission");
            Assistant.Record(1,day,12);
            Expect(Assistant.ConfirmedBy(1,day)=="","unconfirmed click");
            Assistant.Record(0,day,11);
            panel.Render(null);
            Expect(panel.Item<ProgressBar>("Bar").Value==1,"already signed");
            Expect(Assistant.Work(0,"claim",day)==11,"skip finished");
            panel.Mark(1);
            Expect(!panel.Item<Button>("RunNow").IsEnabled && Assistant.ConfirmedBy(1,day)=="手动确认","manual completed");
            panel.Mark(1);
            Expect(Assistant.ConfirmedBy(1,day)=="" && panel.Item<Button>("RunNow").IsEnabled,"undo");
            panel.window.ShowInTaskbar=false;
            panel.window.ShowActivated=false;
            panel.window.Left=-12000;panel.window.Top=-12000;panel.window.WindowStartupLocation=WindowStartupLocation.Manual;
            panel.window.Show();
            Expect(ClientMenu.ShouldClose("claim",DailyClaim.Confirmed,true) &&
                   ClientMenu.ShouldClose("claim",DailyClaim.Already,true),"only verified claims");
            Expect(!ClientMenu.ShouldClose("claim",DailyClaim.Confirmed,false) &&
                   !ClientMenu.ShouldClose("claim",DailyClaim.Already,false),"preserve existing windows");
            foreach(string mode in new[]{"check","open","peek"})
                Expect(!ClientMenu.ShouldClose(mode,DailyClaim.Confirmed,true),"no auto-close on "+mode);
            foreach(int code in new[]{10,12,14,15,16,17,18,19,20,21,22,23,24})
                Expect(!ClientMenu.ShouldClose("claim",code,true),"preserve on failure "+code);
            // 隔离的第二个测试窗口接收正常关闭消息，原窗口应保持可用。
            var secondary=new Window{ShowActivated=false,ShowInTaskbar=false,Left=-12000,Top=-12000,
                                     WindowStartupLocation=WindowStartupLocation.Manual,Width=100,Height=100};
            secondary.Show();
            var handle=new System.Windows.Interop.WindowInteropHelper(secondary).Handle;
            using(var current=System.Diagnostics.Process.GetCurrentProcess()) {
                Expect(!ClientMenu.LaunchedClient(true,null,current),"no launch proof");
                Expect(!ClientMenu.RequestClose(handle,-1),"wrong process");
                Expect(ClientMenu.RequestClose(handle,current.Id),"normal close");
            }
            secondary.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate {}));
            Expect(!secondary.IsVisible && panel.window.IsVisible,"close only matching test window");
            panel.Render(null);
            // 不进入消息循环，不触发外部客户端检查。
            panel.window.UpdateLayout();
            var content=(FrameworkElement)panel.window.Content;
            ((System.Windows.Controls.ScrollViewer)content).Background=panel.window.Background;
            content.UpdateLayout();
            var bmp=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth),(int)Math.Ceiling(content.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(content);
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Assistant.exe+".preview.png"))png.Save(stream);
            panel.window.Close();
            Assistant.Record(1,day,13);
            Expect(Assistant.ConfirmedBy(1,day)=="客户端确认","auto confirmed");
            Expect(Assistant.ConfirmedBy(1,"2000-01-01")=="","day reset");
            Expect(DailyClaim.Next(true,new[]{"今日已领取","活动规则"},new string[0],2)=="#done","WorkBuddy done");
            Expect(DailyClaim.Next(false,new[]{"今日已签到","退出登录"},new string[0],1)=="#done","TRAE done");
            Expect(DailyClaim.Next(true,new[]{"已签到","活动规则","领取今日礼包"},new[]{"领取今日礼包"},2)!="#done","history");
            Expect(DailyClaim.Next(false,new[]{"每日签到","退出登录"},new[]{"每日签到"},1)=="每日签到","claim");
            Expect(ClientMenu.IsDailyReceipt(16,1,1,1),"TRAE receipt");
            Expect(ClientMenu.IsBuddyCard(17,1,1,1,1),"daily points card");
            Expect(ClientMenu.ActiveDot(16,6) && !ClientMenu.ActiveDot(6,6),"active station indicator");
            Expect(DailyClaim.CompletionLabel("今日已领取") && DailyClaim.CompletionLabel("签到成功") &&
                   !DailyClaim.CompletionLabel("领取今日礼包"),"do not submit again on receipt");
            Expect(ClientMenu.CardRoute(0,"用户头像",false,false,true,false,false)=="Buddy加油站","open carousel directly");
            Expect(ClientMenu.CardRoute(0,"用户头像",false,true,true,true,false)=="立即领取","direct daily card");
            Expect(ClientMenu.CardRoute(1,"#wait",true,true,true,true,false)=="用户头像","dismiss menu without station");
            Expect(ClientMenu.CardRoute(2,"#wait",false,true,true,true,true)=="立即领取","active daily reward");
            Expect(ClientMenu.CardRoute(2,"#wait",false,true,true,false,true)=="#wait" &&
                   ClientMenu.CardRoute(3,"#wait",false,true,true,true,true)=="#wait" &&
                   ClientMenu.CardRoute(0,"#login",false,true,true,true,false)=="#login","inactive or finished");
            Expect(!ClientMenu.IsBuddyCard(17,1,0,1,1) && !ClientMenu.IsBuddyCard(17,0,1,1,1) &&
                   !ClientMenu.IsBuddyCard(17,1,1,0,1) && !ClientMenu.IsBuddyCard(17,1,1,1,2) &&
                   !ClientMenu.IsBuddyCard(50,1,1,1,1),"ignore unrelated promotion");
            Expect(ClientMenu.IsSubmission(true,"立即领取") && ClientMenu.IsSubmission(true,"领取今日礼包") &&
                   !ClientMenu.IsSubmission(true,"Buddy加油站") && !ClientMenu.IsSubmission(false,"每日签到") &&
                   ClientMenu.IsSubmission(false,"签到") && !ClientMenu.IsSubmission(false,"立即领取"),"only submit once");
            Expect(ClientMenu.StationName("Buddy加油站 每日可领")=="Buddy加油站" &&
                   ClientMenu.StationName("Buddy加油站推荐")==null,"station title boundary");
            Expect(DailyClaim.Next(true,new[]{"Buddy加油站","用户头像"},new[]{"用户头像"},0)=="用户头像","carousel is not an open menu");
            Expect(ClientMenu.IsSignCard(12,1,1,0,1),"real sign button");
            Expect(!ClientMenu.IsSignCard(12,1,1,1,1) && !ClientMenu.IsSignCard(12,0,1,0,1) &&
                   !ClientMenu.IsSignCard(60,1,1,0,1) && !ClientMenu.IsSignCard(12,1,1,0,2),"ignore unrelated sign");
            Expect(!ClientMenu.IsDailyReceipt(16,0,0,1) && !ClientMenu.IsDailyReceipt(130,1,1,1),"unrelated reward");
            Expect(DailyClaim.Next(true,new[]{"今日已领取","请先登录"},new string[0],2)=="#login","login");
            Expect(DailyClaim.Next(true,new[]{"购买积分"},new[]{"购买积分"},2)=="#wait","not purchase");
            Expect(DailyClaim.Reserve(Path.Combine(store,"attempt-WorkBuddy.txt"),day) && !DailyClaim.Reserve(Path.Combine(store,"attempt-WorkBuddy.txt"),day),"daily guard");
            return 0;
        } finally {
            File.Delete(Path.Combine(store,"auto-run-Trae.txt"));
            File.Delete(Path.Combine(store,Assistant.AttemptKey(1)+".txt"));
            File.Delete(Path.Combine(store,"path-Trae.txt"));
            File.Delete(Path.Combine(store,"Trae CN.exe"));
            foreach(string file in new[]{"auto-run-WorkBuddy","last-reminder","auto-click","checked-WorkBuddy","checked-Trae","result-WorkBuddy","result-Trae","attempt-Trae","attempt-WorkBuddy"}) File.Delete(Path.Combine(store,file+".txt"));
            File.Delete(Path.Combine(store,"window-trace.log"));
            File.Delete(Path.Combine(store,"window-trace.log.1"));
            Directory.Delete(store);
        }
    }
}
