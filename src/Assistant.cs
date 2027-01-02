using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("AutoCheckin")]
[assembly: AssemblyDescription("WorkBuddy 与 TRAE 国内版每日签到助手")]
[assembly: AssemblyProduct("AutoCheckin")]
[assembly: AssemblyVersion("0.1.2.0")]
[assembly: AssemblyFileVersion("0.1.2.0")]
[assembly: AssemblyCopyright("Copyright (c) 2026 AutoCheckin contributors")]

internal static class Assistant {
    internal static string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WorkBuddy-Trae-Reminder");
    internal static readonly string exe = Assembly.GetExecutingAssembly().Location;
    internal static readonly string[] ids = {"WorkBuddy","Trae"}, names = {"WorkBuddy","TRAE 国内版"};
    internal static readonly string[] modes = {"Off","WorkBuddy","Trae","Both"};
    internal static string Day { get {return DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);} }
    internal static string Read(string file) {
        string path=Path.Combine(folder,file+".txt");
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }
    internal static void Write(string file, string value) {
        string path=Path.Combine(folder,file+".txt");
        string tmp=path+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp,value,new UTF8Encoding(false));
        try { if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path); }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    internal static string ConfirmedBy(int i, string day) {
        string record=Read("checked-"+ids[i]);
        if(record==day+"|client") return "客户端确认";
        if(record==day+"|manual") return "手动确认";
        return "";
    }
    internal static int Code(int i,string day) {
        string row=Read("result-"+ids[i]);
        int n;
        if(row.StartsWith(day+"|") && int.TryParse(row.Substring(11),out n)) return n;
        if(Read(AttemptKey(i))==day) return 14;
        string legacy=Read("last-run");
        if(!legacy.StartsWith(day+" ")) return 0;
        foreach(var line in legacy.Split('\n')) {
            if(!line.StartsWith(names[i]+"  ")) continue;
            if(line.Contains("界面显示今天已领") || line.Contains("界面显示签到或领取成功")) return 11;
            if(line.Contains("窗口响应超时")) return 18;
            if(line.Contains("未找到可用")) return 10;
        }
        return 0;
    }
    internal static void Record(int i, string day, int code) {
        if(day!=Day) return;
        if(code==11 || code==13) Write("checked-"+ids[i],day+"|client");
        Write("result-"+ids[i],day+"|"+code);
    }
    internal static string Detail(int n) {
        switch(n) {
            case 10: return "未识别到签到按钮。请打开签到页，再点「检查状态」。";
            case 12: case 14: return "今天已尝试领取，结果待确认，不再重复点击。";
            case 15: return "请在客户端登录或完成验证，再检查状态。";
            case 16: return "页面信息不明确，请打开签到页后核对。";
            case 17: return "客户端启动或检查失败，请确认安装路径。";
            case 18: return "上次检查超时，请在客户端核对。";
            case 19: return "已找到可用的签到按钮，尚未提交。";
            case 20: return "已打开客户端，请手动签到后确认。";
            case 21: return "无法读取客户端页面。请保存工作并退出客户端，再由助手打开。";
            case ClientMenu.MissingAgent: return "未找到 TRAE 的 Agent 主界面。请打开 Agent 后再检查。";
            case ClientMenu.NotForeground: return "客户端未保持在前台，本次未提交。请切回客户端后再试。";
            case 22: return "未找到客户端，请在「每日设置」选择程序位置。";
            default: return "尚未获得今天的签到结果。";
        }
    }

    // 自动任务只按平台、当天实际状态和最近一次自动处理时间决定是否需要启动。
    // 旧版 attempt-Trae 记录的是进入菜单，不能用来判断真正的提交。
    internal static string AttemptKey(int i) { return i==1?"attempt-Trae-submit":"attempt-WorkBuddy"; }
    internal static bool Pending(int i, string day, string options, DateTime now) {
        if(ConfirmedBy(i,day)!="" || Read(AttemptKey(i))==day) return false;
        string[] prev=Read("auto-run-"+ids[i]).Split('|');
        if(prev.Length!=3 || prev[0]!=day) return true;
        if(options!="Both" && options!=ids[i]) return false;
        long last; int count;
        if(!long.TryParse(prev[1],out last) || !int.TryParse(prev[2],out count)) return true;
        if(count>=2 || now.Ticks-last<TimeSpan.FromMinutes(10).Ticks) return false;
        int code=Code(i,day);
        return code==ClientMenu.NotForeground || code==0 || code==10 || (i==1 && (code==12 || code==14 || code==ClientMenu.MissingAgent)) || code==15 || code==16 || code==17 || code==18 || code==19 || code==20 || code==21;
    }
    internal static void BeginAuto(int i,string day,DateTime now) {
        string file="auto-run-"+ids[i];
        string[] prev=Read(file).Split('|');
        int count=0;
        if(prev.Length==3 && prev[0]==day)int.TryParse(prev[2],out count);
        Write(file,day+"|"+now.Ticks+"|"+(count+1));
    }
    internal static void AutoNote(string message) {
        Trace(-1,message);
        Write("auto-status",DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)+"  "+message);
    }
    // 只写固定阶段、耗时、状态码，不保存窗口标题、页面文本或异常消息。
    internal static void Trace(int i,string stage) {
        try {
            string path=Path.Combine(folder,"window-trace.log");
            if(File.Exists(path) && new FileInfo(path).Length>=128*1024) {
                if(File.Exists(path+".1")) File.Replace(path,path+".1",null);
                else File.Move(path,path+".1");
            }
            File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture)+
                " ["+(i<0?"自动":ids[i])+"] "+stage+Environment.NewLine,Encoding.UTF8);
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }

    static readonly string sid=WindowsIdentity.GetCurrent().User.Value;
    static readonly string taskName="DailyCheckin-WorkBuddy-TRAE-"+sid;
    static dynamic Scheduler() {
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect(); return service;
    }
    internal static bool Scheduled() {
        try { return Scheduler().GetFolder(@"\").GetTask(taskName).Enabled; } catch {return false;}
    }
    internal static void Schedule(bool remove) {
        dynamic svc=Scheduler(), root=svc.GetFolder(@"\");
        dynamic old=null;
        try {old=root.GetTask(taskName);}
        catch(COMException e) { if((uint)e.HResult!=0x80070002u) throw; }
        catch(FileNotFoundException) {}
        if(old!=null) {
            dynamic actions=old.Definition.Actions;
            if(actions.Count!=1) throw new Exception("同名任务包含其他操作，已停止。");
            dynamic action=actions.Item(1);
            string path=action.Path, args=action.Arguments;
            bool owned=String.Equals(path,exe,StringComparison.OrdinalIgnoreCase) && args=="--auto";
            if(!owned) throw new Exception("已有任务指向其他版本。请先在原来的助手中卸载每日任务。");
        }
        if(remove) { if(old!=null) root.DeleteTask(taskName,0); return; }
        dynamic task=svc.NewTask(0);
        task.RegistrationInfo.Description="每日首次登录或解锁时检查签到状态，跳过已确认的平台。";
        task.Principal.UserId=sid; task.Principal.LogonType=3; task.Principal.RunLevel=0;
        task.Settings.DisallowStartIfOnBatteries=false; task.Settings.StopIfGoingOnBatteries=false;
        task.Settings.MultipleInstances=2; task.Settings.ExecutionTimeLimit="PT15M";
        dynamic login=task.Triggers.Create(9); login.UserId=sid; login.Delay="PT10S";
        dynamic unlock=task.Triggers.Create(11); unlock.UserId=sid; unlock.StateChange=8; unlock.Delay="PT3S";
        dynamic run=task.Actions.Create(0); run.Path=exe; run.Arguments="--auto"; run.WorkingDirectory=Path.GetDirectoryName(exe);
        root.RegisterTaskDefinition(taskName,task,6,sid,null,3,null);
    }

    internal static int Work(int i,string mode,string day) {
        if(ConfirmedBy(i,day)!="" || day!=Day) return 11;
        try {
            Trace(i,"开始检查 "+mode);
            using(var worker=Process.Start(new ProcessStartInfo(exe,"--worker "+i+" "+mode+" "+day){UseShellExecute=false,CreateNoWindow=true})) {
                if(mode!="peek")Trace(i,"前台授权请求 "+ClientMenu.AllowSetForegroundWindow(worker.Id));
                if(worker.WaitForExit(mode=="peek"?5000:65000)) {
                    Trace(i,"检查结束，状态码 "+worker.ExitCode);
                    return worker.ExitCode;
                }
                Trace(i,"检查进程超时，停止本次检查");
                if(!worker.HasExited) {worker.Kill();worker.WaitForExit(2000);}
                return 18;
            }
        } catch(Exception e) {Trace(i,"启动或等待失败 "+e.GetType().Name);return 17;}
    }
    [STAThread]
    static int Main(string[] args) {
        bool test=args.Length==1 && args[0]=="--test";
        try {
            if(test) return Tests.Run();
            Directory.CreateDirectory(folder);
            if(args.Length==4 && args[0]=="--worker") {
                int index;
                if (!Int32.TryParse(args[1],out index) || index<0 || index>=ids.Length) return 17;
                if(args[2]!="claim" && args[2]!="check" && args[2]!="peek" && args[2]!="open") return 17;
                if(args[3]!=Day || (args[2]!="peek" && ConfirmedBy(index,Day)!="")) return 14;
                string client=ClientPaths.Find(index);
                if(client==null) return 22;
                int result=17;
                Thread thread=new Thread(delegate() {
                    try {result=ClientMenu.Run(index==0,client,Path.Combine(folder,AttemptKey(index)+".txt"),
                                   args[2]);}
                    catch(Exception e) {Trace(index,"检查失败 "+e.GetType().Name);result=17;}
                });
                thread.SetApartmentState(ApartmentState.MTA); thread.Start(); thread.Join(); return result;
            }
            bool auto=args.Length==1 && args[0]=="--auto";
            if(auto) {
                var mode=Read("auto-click");
                if(!Pending(0,Day,mode,DateTime.Now) && !Pending(1,Day,mode,DateTime.Now)) {
                    AutoNote(ConfirmedBy(0,Day)!="" && ConfirmedBy(1,Day)!="" ?
                        "两个平台今天已确认，未重复领取。" : "已跳过，已处理或尚未到重试时间。"); return 0;
                }
                int delay=ClientMenu.DesktopDelay();
                if(delay>0) {
                    AutoNote("桌面刚启动，等待 "+delay+" 秒后检查。");
                    Thread.Sleep(delay*1000);
                }
                AutoNote("已触发，正在等待客户端。");
            }
            var app=new Application();
            app.DispatcherUnhandledException+=(s,e)=>{MessageBox.Show(e.Exception.Message,"签到助手");e.Handled=true;};
            var panel=new Dashboard(auto);
            return app.Run(panel.window);
        } catch(Exception ex) {
            if(test) File.WriteAllText(exe+".test.txt",ex.ToString());
            else if(args.Length==0) MessageBox.Show(ex.Message,"签到助手");
            return 1;
        }
    }
}
