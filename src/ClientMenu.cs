using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using Accessibility;

// Chromium 首次收到 MSAA 查询时可能只返回空容器，等渲染器就绪后再读。
// 不记录用户名、对话内容或文档文本，不发送全局鼠标、键盘输入。
public static class ClientMenu {
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr h,uint obj,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IAccessible a);
    [DllImport("oleacc.dll")] static extern int AccessibleChildren(IAccessible a,int start,int count,[Out,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=2)]object[] output,out int result);
    delegate bool ChildProc(IntPtr hwnd,IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hwnd,ChildProc cb,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(ChildProc cb,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder b,int n);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]internal static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder b,int n);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool PostMessage(IntPtr h,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int command);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    internal const int MissingAgent=23;
    internal const int NotForeground=24;
    internal static bool NeedsFocus(bool peek,int step) {
        // 静默预览及提交后的回执检查都不切换窗口。
        return !peek && step!=3;
    }
    internal static bool InFront(IntPtr window) {
        return window!=IntPtr.Zero && GetForegroundWindow()==window &&
               IsWindowVisible(window) && !IsIconic(window);
    }
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [StructLayout(LayoutKind.Sequential)] struct LastInput {internal uint size,time;}
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput input);
    static uint? LastInputTime() {
        var info=new LastInput{size=(uint)Marshal.SizeOf(typeof(LastInput))};
        return GetLastInputInfo(ref info)?(uint?)info.time:null;
    }
    internal static int StartupDelay(double desktopSeconds) {
        return (int)Math.Min(20,Math.Max(0,Math.Ceiling(30-desktopSeconds)));
    }
    internal static int DesktopDelay() {
        int pid;
        if(GetWindowThreadProcessId(GetShellWindow(),out pid)==0)return 10;
        try {
            using(var shell=Process.GetProcessById(pid))
                return StartupDelay((DateTime.UtcNow-shell.StartTime.ToUniversalTime()).TotalSeconds);
        } catch(ArgumentException) {} catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
        return 10;
    }
    // 超时后丢弃结果。后台线程仅查询，不在迟到的回调里激活窗口或操作按钮。
    internal static bool ReadWithin<T>(Func<T> read,int timeout,out T result,Action poll=null) where T:class {
        T value=null;
        Exception error=null;
        var reader=new Thread(delegate() {
            try {value=read();} catch(Exception e) {error=e;}
        });
        reader.IsBackground=true;
        reader.SetApartmentState(ApartmentState.MTA);
        reader.Start();
        var timer=Stopwatch.StartNew();
        while(!reader.Join(Math.Min(80,timeout))) {
            if(timer.ElapsedMilliseconds>=timeout){result=null;return false;}
            if(poll!=null)poll();
        }
        if(error!=null)throw error;
        result=value;
        return true;
    }
    static System.Windows.Automation.AutomationElement FocusTarget(IntPtr window) {
        var target=System.Windows.Automation.AutomationElement.FromHandle(window);
        if(target==null || target.Current.IsKeyboardFocusable)return target;
        return target.FindFirst(System.Windows.Automation.TreeScope.Descendants,
            new System.Windows.Automation.AndCondition(
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty,System.Windows.Automation.ControlType.Document),
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.IsKeyboardFocusableProperty,true)));
    }
    // 一个平台的一次检查共用三次机会。用户输入后切走时不再争抢前台。
    internal sealed class FocusGuard {
        int attempts;
        uint? lastInput;
        long since=-1;
        internal bool Begin(uint? input) {
            if(attempts>=3 || (attempts>0 && (!input.HasValue || input!=lastInput)))return false;
            attempts++;
            lastInput=input;
            return true;
        }
        internal bool Ready {get;private set;}
        internal void Lost() {Ready=false;since=-1;}
        internal bool Sample(bool front,long now) {
            if(!front){Lost();return false;}
            if(since<0)since=now;
            return Ready=now-since>=700;
        }
        internal bool Prepare(IntPtr window,int pid,Action<string> log) {
            if(window==IntPtr.Zero)return false;
            if(Ready && InFront(window))return true;
            Lost();
            while(Begin(LastInputTime())) {
                Lost();
                log("前台检查 "+attempts+"/3");
                if(attempts>1)Thread.Sleep(700);
                int owner;
                if(GetWindowThreadProcessId(window,out owner)==0 || owner!=pid || !IsWindowVisible(window)) {
                    log("目标窗口消失或进程已改变");return false;
                }
                if(!InFront(window) && lastInput!=LastInputTime())break;
                if(IsIconic(window)) {
                    log("恢复最小化窗口");
                    ShowWindowAsync(window,9);
                    for(int i=0;i<20 && IsIconic(window);i++)Thread.Sleep(75);
                    if(IsIconic(window))continue;
                }
                if(!InFront(window) && lastInput==LastInputTime())
                    log("请求切换前台 "+SetForegroundWindow(window));
                var elapsed=Stopwatch.StartNew();
                bool queried=false;
                while(elapsed.ElapsedMilliseconds<3500) {
                    if(InFront(window)) {
                        if(Sample(true,elapsed.ElapsedMilliseconds)) {
                            log("前台已稳定");
                            return true;
                        }
                    } else {
                        if(since>=0){Lost();log("稳定期间失焦");break;}
                        if(lastInput!=LastInputTime())break;
                        if(!queried && elapsed.ElapsedMilliseconds>=400) {
                            queried=true;
                            try {
                                System.Windows.Automation.AutomationElement target;
                                log("查询辅助聚焦控件");
                                if(!ReadWithin(()=>FocusTarget(window),1500,out target))log("辅助聚焦控件查询超时");
                                else if(target!=null && !InFront(window) && lastInput==LastInputTime() &&
                                    GetWindowThreadProcessId(window,out owner)!=0 && owner==pid && IsWindowVisible(window) && !IsIconic(window)) {
                                    log("请求辅助聚焦");
                                    target.SetFocus();
                                }
                            } catch(Exception e) {log("辅助聚焦失败 "+e.GetType().Name);}
                        }
                    }
                    Thread.Sleep(70);
                }
            }
            log(lastInput!=LastInputTime()?"失焦后检测到用户输入，停止切换":"未能稳定置前，停止切换");
            return false;
        }
    }
    internal static bool IsAgentWindow(string cls,string title) {
        return cls=="Chrome_WidgetWin_1" && title=="TRAE CN - Agent";
    }
    // Agent 打开任务后标题会随之变化。仅匹配已核实进程的顶层应用文档，
    // 不使用任务名、项目内容或嵌入页面来选择操作目标。
    internal static bool IsAgentDocument(string value) {
        Uri uri;
        return Uri.TryCreate(value,UriKind.Absolute,out uri) && uri.Scheme=="vscode-file" &&
            uri.Host=="vscode-app" && uri.AbsolutePath.EndsWith(
                "/resources/app/out/vs/code/electron-browser/solo/solo-lite.html",StringComparison.OrdinalIgnoreCase);
    }
    static bool HasAgentDocument(Process p,IntPtr window,ref bool empty) {
        IntPtr render=Renderer(p,window,true);
        if(render==IntPtr.Zero)return false;
        try {
            Guid iid=typeof(IAccessible).GUID;
            IAccessible root;
            if(AccessibleObjectFromWindow(render,0xfffffffc,ref iid,out root)!=0 || root==null)return false;
            if(root.accChildCount==0)empty=true;
            return Convert.ToInt32(root.get_accRole(0))==15 && IsAgentDocument(root.get_accValue(0));
        } catch(COMException){return false;}
    }
    // TRAE 的 Agent、IDE 和启动窗口共用一个进程，主窗口会随焦点变化。
    internal static IntPtr TargetWindow(Process p,bool buddy) {
        bool ignored;
        return TargetWindow(p,buddy,false,out ignored);
    }
    static IntPtr TargetWindow(Process p,bool buddy,bool allowRestore,out bool empty) {
        empty=false;
        if(buddy)return p.MainWindowHandle;
        int id=p.Id;
        var found=new List<IntPtr>();
        var possible=new List<IntPtr>();
        var minimized=new List<IntPtr>();
        if(!EnumWindows((h,unused)=>{
            int pid;GetWindowThreadProcessId(h,out pid);
            if(pid!=id || !IsWindowVisible(h))return true;
            var cls=new StringBuilder(64);var title=new StringBuilder(96);
            GetClassName(h,cls,cls.Capacity);GetWindowText(h,title,title.Capacity);
            if(IsAgentWindow(cls.ToString(),title.ToString()))found.Add(h);
            else if(cls.ToString()=="Chrome_WidgetWin_1") {
                possible.Add(h);
                if(allowRestore && IsIconic(h) && title.Length>0 && title.ToString()!="TRAE CN" &&
                   !title.ToString().EndsWith(" - TRAE CN",StringComparison.OrdinalIgnoreCase))minimized.Add(h);
            }
            return true;
        },IntPtr.Zero))return IntPtr.Zero;
        foreach(var h in possible)if(HasAgentDocument(p,h,ref empty))found.Add(h);
        // 最小化后 Chromium 可能撤掉文档窗口。仅恢复唯一候选，再重新核实
        // 文档；候选句柄本身不能用于读取账号或点击。
        if(found.Count==0 && minimized.Count==1 && IsIconic(minimized[0]))
            ShowWindowAsync(minimized[0],9);
        if(found.Count>1)throw new InvalidOperationException("Multiple TRAE Agent windows");
        return found.Count==1?found[0]:IntPtr.Zero;
    }
    internal static IntPtr Renderer(Process p,IntPtr window,bool identifyOnly=false) {
        if(window==IntPtr.Zero)return IntPtr.Zero;
        var windows=new List<IntPtr>();
        EnumChildWindows(window,(h,unused)=>{
            int pid; GetWindowThreadProcessId(h,out pid);
            if(pid!=p.Id || (!identifyOnly && !IsWindowVisible(h)))return true;
            var b=new StringBuilder(120);GetClassName(h,b,120);
            if(b.ToString()=="Chrome_RenderWidgetHostHWND")windows.Add(h);
            return true;
        },IntPtr.Zero);
        return windows.Count==1?windows[0]:IntPtr.Zero;
    }
    internal static bool IsOpen(bool buddy, string path) {
        try {
            using(Process p=DailyClaim.FindClient(buddy,path)) return p!=null;
        } catch(InvalidOperationException){return true;} catch {return false;}
    }
    internal sealed class Snapshot {
        internal readonly List<string> labels=new List<string>(), actions=new List<string>();
        internal readonly List<IAccessible> targets=new List<IAccessible>();
        internal int size;
        internal bool truncated;
        internal bool dailyConfirmed;
        internal bool rewardReceived;
        internal IAccessible signButton;
        internal IAccessible dailyCardButton,stationDot;
        internal bool stationActive;
        readonly List<IAccessible> cardButtons=new List<IAccessible>();
        int cardTitles,cardDaily,cardTerms;
        readonly List<IAccessible> signCandidates=new List<IAccessible>();
        int titles, terms, receipts;
        int left,top,width,height;
        readonly bool buddy;
        internal Snapshot(bool isBuddy) {buddy=isBuddy;}
        internal void Walk(IAccessible a,int depth) {
            if(a==null)return;
            if(size>=2500 || depth>70){truncated=true;return;}
            int role=Convert.ToInt32(a.get_accRole(0));
            if(role==42)return; // 编辑框
            if(depth==0) a.accLocation(out left,out top,out width,out height,0);
            int start=size,oldTitles=titles,oldTerms=terms,oldReceipts=receipts;
            int oldCandidates=signCandidates.Count;
            int oldCardTitles=cardTitles,oldCardDaily=cardDaily,oldCardTerms=cardTerms,oldButtons=cardButtons.Count;
            size++;
            int flags=Convert.ToInt32(a.get_accState(0));
            string name=(a.get_accName(0)??"").Trim();
            if(buddy && (flags & 0x18001)==0) {
                if(role==41 && name=="领取成功")rewardReceived=true;
                if(role==41 && name=="Buddy加油站")cardTitles++;
                if(role==41 && name=="每日可领")cardDaily++;
                if(role==41 && name.StartsWith("积分，有效期为领取之日起",StringComparison.Ordinal))cardTerms++;
                if(role==43 && name=="立即领取" && !String.IsNullOrEmpty(a.get_accDefaultAction(0))){
                    int bx,by,bw,bh;
                    a.accLocation(out bx,out by,out bw,out bh,0);
                    if(bw>30 && bh>12 && bx>=left && by>=top+height/2 && bx<left+width/3 && by+bh<=top+height+2)
                        cardButtons.Add(a);
                }
            }
            if(!buddy && (flags & 0x18000)==0) {
                if(role==41 && name=="每日签到")titles++;
                if(role==41 && name=="免费用户签到得")terms++;
                if(role==43 && name=="已领取")receipts++;
                if(role==43 && name=="签到" && (flags&1)==0 && !String.IsNullOrEmpty(a.get_accDefaultAction(0))) {
                    int bx,by,bw,bh;
                    a.accLocation(out bx,out by,out bw,out bh,0);
                    if(bw>0 && bh>0 && bx>=left && by>=top && bx+bw<=left+width+2 && by+bh<=top+height+2)
                        signCandidates.Add(a);
                }
            }
            int count=a.accChildCount;
            bool menu=buddy ? role==57 && count==2 : role==43 && count==3;
            bool known=DailyClaim.IsLabel(name);
            bool stationEntry=buddy && role==43 && labels.Contains("积分余额") && labels.Contains("套餐") && StationName(name)!=null;
            if(stationEntry){known=true;name=StationName(name);}
            bool hasImage=false;
            if(count>0 && count<2500) {
                int got; object[] items=new object[count];
                if(AccessibleChildren(a,0,count,items,out got)<0){truncated=true;return;}
                for(int k=0;k<got && !truncated;k++){
                    var child=items[k] as IAccessible;
                    if(child==null)continue;
                    if(menu && HasIcon(child,2))hasImage=true;
                    Walk(child,depth+1);
                }
            } else if(count>=2500)truncated=true;
            // TRAE 的签到卡片同时包含标题、奖励说明和已领取按钮。
            // 只在同一小块区域内判定，避免把其他活动的领取状态算成签到。
            if(IsDailyReceipt(size-start,titles-oldTitles,terms-oldTerms,receipts-oldReceipts))dailyConfirmed=true;
            if(IsBuddyCard(size-start,cardTitles-oldCardTitles,cardDaily-oldCardDaily,cardTerms-oldCardTerms,cardButtons.Count-oldButtons)){
                var candidate=cardButtons[oldButtons];
                if(dailyCardButton!=null && !Object.ReferenceEquals(dailyCardButton,candidate))truncated=true;
                dailyCardButton=candidate;
            }
            if(IsSignCard(size-start,titles-oldTitles,terms-oldTerms,receipts-oldReceipts,signCandidates.Count-oldCandidates)) {
                var candidate=signCandidates[oldCandidates];
                if(signButton!=null && !Object.ReferenceEquals(signButton,candidate))truncated=true;
                signButton=candidate;
            }
            if((!known && !hasImage) || (flags & 0x18000)!=0)return;
            int x,y,w,h;
            a.accLocation(out x,out y,out w,out h,0);
            if(w<=0 || h<=0 || x<left-1 || y<top-1 || x>=left+width || y>=top+height)return;
            if(hasImage && x-left<width/5 && y-top>height*0.82 && w>h && h<height/6) name="用户头像";
            else if(!known)return;
            // 左下角轮播的标题和分页圆点与账户菜单同名，不可当作入口。
            bool isStation=buddy && (name=="Buddy加油站" || name=="Buddy 加油站");
            if(isStation && role==43 && w<32 && h<12 && x-left<width/4 && y-top>height/2 && (flags&1)==0) {
                if(stationDot!=null)truncated=true;
                stationDot=a;
                stationActive=ActiveDot(w,h);
            }
            if(isStation && role==43 && (!stationEntry || w<32 || h<12 || x-left>=width/3))return;
            if(isStation && role==41 && (y-top>height*0.72 && x-left<width/4))return;
            labels.Add(name);
            if((flags & 1)!=0 || String.IsNullOrEmpty(a.get_accDefaultAction(0)))return;
            if(role!=43 && role!=12 && role!=57 && role!=62)return;
            actions.Add(name);targets.Add(a);
        }
        static bool HasIcon(IAccessible a,int depth) {
            if(Convert.ToInt32(a.get_accRole(0))==40)return true;
            int count=a.accChildCount;
            if(depth<=0||count<1||count>3)return false;
            int got;var children=new object[count];
            AccessibleChildren(a,0,count,children,out got);
            foreach(object item in children)if(item is IAccessible && HasIcon((IAccessible)item,depth-1))return true;
            return false;
        }
    }
    internal static string StationName(string name) {
        foreach(string word in new[]{"Buddy加油站","Buddy 加油站"})
            if(name==word || (name.StartsWith(word,StringComparison.Ordinal) && char.IsWhiteSpace(name[word.Length])))return word;
        return null;
    }
    internal static bool IsDailyReceipt(int count,int titles,int terms,int receipts) {
        return count<=26 && titles==1 && terms==1 && receipts==1;
    }
    internal static bool IsBuddyCard(int count,int titles,int daily,int terms,int buttons) {
        return count<=30 && titles==1 && daily==1 && terms==1 && buttons==1;
    }
    internal static bool ActiveDot(int width,int height) {
        return height>0 && width>=2*height && width<32 && height<12;
    }
    internal static string CardRoute(int step,string next,bool account,bool card,bool dot,bool active,bool rotated) {
        if(step==3 || (next!="用户头像" && next!="#wait"))return next;
        // 部分版本账户菜单没有加油站，先收起菜单再使用侧栏。
        if(account)return step==1 && dot && next=="#wait"?"用户头像":next;
        if(card && (!dot || active))return "立即领取";
        if(dot && !active && !rotated)return "Buddy加油站";
        return next;
    }
    static bool StillDailyCard(IAccessible dot) {
        if(dot==null)return true;
        int x,y,w,h;
        dot.accLocation(out x,out y,out w,out h,0);
        return ActiveDot(w,h) && StationName((dot.get_accName(0)??"").Trim())!=null &&
               (Convert.ToInt32(dot.get_accState(0)) & 0x18001)==0;
    }
    internal static bool IsSignCard(int count,int titles,int terms,int receipts,int candidates) {
        return count<=26 && titles==1 && terms==1 && receipts==0 && candidates==1;
    }
    internal static bool IsSubmission(bool buddy,string action) {
        return buddy ? action=="立即领取" || action=="领取今日礼包" : action=="签到";
    }
    internal static bool ShouldClose(string mode,int result,bool launchedHere) {
        return launchedHere && mode=="claim" && (result==DailyClaim.Confirmed || result==DailyClaim.Already);
    }

    // WorkBuddy.exe 会启动版本目录中的 WorkBuddy-app.exe。后台已有实例、
    // 其他进程或无法核实启动关系时均保留窗口。
    internal static bool LaunchedClient(bool buddy,Process launcher,Process client) {
        if(launcher==null || client==null || client.HasExited)return false;
        if(launcher.Id==client.Id)return !launcher.HasExited;
        if(!buddy || client.StartTime.ToUniversalTime()<launcher.StartTime.ToUniversalTime())return false;
        using(var info=new System.Management.ManagementObject("Win32_Process.Handle='"+client.Id+"'")) {
            info.Options.Timeout=TimeSpan.FromSeconds(2);
            return Convert.ToInt32(info["ParentProcessId"])==launcher.Id;
        }
    }
    internal static bool RequestClose(IntPtr window,int pid) {
        int actual;
        if(window==IntPtr.Zero || !IsWindowVisible(window) || !IsWindowEnabled(window) ||
           GetWindowThreadProcessId(window,out actual)==0 || actual!=pid)return false;
        // WM_CLOSE 等同于请求关闭这一个窗口，保存提示、取消和最小化到托盘由客户端处理。
        return PostMessage(window,0x0010,IntPtr.Zero,IntPtr.Zero);
    }
    static void CloseAfterReceipt(bool buddy,Process launcher,Process client,IntPtr window,IntPtr render) {
        int index=buddy?0:1;
        try {
            if(!LaunchedClient(buddy,launcher,client)){Assistant.Trace(index,"保留非本次启动的窗口");return;}
            client.Refresh();
            if(TargetWindow(client,buddy)!=window || Renderer(client,window)!=render || !InFront(window)) {
                Assistant.Trace(index,"窗口已改变或失焦，保留窗口");return;
            }
            if(!RequestClose(window,client.Id)){Assistant.Trace(index,"关闭请求失败");return;}
            for(int i=0;i<20 && IsWindowVisible(window) && !IsIconic(window);i++)Thread.Sleep(100);
            Assistant.Trace(index,IsWindowVisible(window) && !IsIconic(window)?"关闭请求后窗口仍可见，不强退":"窗口已关闭或收起");
        } catch(Exception e) {
            Assistant.Trace(index,"关闭时保留窗口 "+e.GetType().Name);
        }
    }
    static Snapshot ReadView(IntPtr render,bool buddy) {
        Guid iid=typeof(IAccessible).GUID;
        IAccessible root;
        if(AccessibleObjectFromWindow(render,0xfffffffc,ref iid,out root)!=0 || root==null)return null;
        var view=new Snapshot(buddy);
        view.Walk(root,0);
        return view;
    }
    internal static int Run(bool buddy,string executable,string marker,string mode) {
        Process launcher=null;
        try {
            if(mode!="peek" && !IsOpen(buddy,executable)) {
                Assistant.Trace(buddy?0:1,"启动客户端");
                launcher=Process.Start(new ProcessStartInfo(executable,mode=="open"?"":"--force-renderer-accessibility"){
                    WorkingDirectory=Path.GetDirectoryName(executable),UseShellExecute=false
                });
            }
            Assistant.Trace(buddy?0:1,"等待目标窗口");
            return Inspect(buddy,executable,marker,mode,launcher);
        } finally {if(launcher!=null)launcher.Dispose();}
    }
    static int Inspect(bool buddy,string executable,string marker,string mode,Process launcher) {
        bool visibleOnly=mode=="peek",openOnly=mode=="open";
        string day=Assistant.Day;
        bool attempted=File.Exists(marker) && File.ReadAllText(marker)==day;
        bool readOnly=mode!="claim" || attempted;
        int step=0, scans=0;
        bool rotated=false,hadReceipt=false;
        bool readable=false,missingAgent=false,emptyWindow=false,allowRestore=!visibleOnly;
        var clock=Stopwatch.StartNew();
        long limit=visibleOnly?2800:45000;
        IntPtr bound=IntPtr.Zero;
        IntPtr activated=IntPtr.Zero;
        var focus=new FocusGuard();
        Action<string> log=message=>Assistant.Trace(buddy?0:1,message);
        int timeouts=0;
        bool waitingRenderer=false;
        while(clock.ElapsedMilliseconds<limit) {
            Thread.Sleep(550);
            Process p;
            try { p=DailyClaim.FindClient(buddy,executable); }
            catch(InvalidOperationException) {return DailyClaim.Ambiguous;}
            using(p) {
            if(p==null || p.HasExited) {if(visibleOnly){log("未找到已打开的客户端");break;}continue;}
            IntPtr window;
            try {window=TargetWindow(p,buddy,allowRestore,out emptyWindow);} catch(InvalidOperationException){return DailyClaim.Ambiguous;}
            allowRestore=false;
            missingAgent=!buddy && window==IntPtr.Zero && !emptyWindow;
            if(window==IntPtr.Zero) {
                if(bound!=IntPtr.Zero || visibleOnly){log(emptyWindow?"窗口未提供控件":"未找到目标窗口");break;}
                continue;
            }
            if(NeedsFocus(visibleOnly,step)) {
                if(activated!=IntPtr.Zero && activated!=window) {
                    log("目标窗口已更换，停止操作");return DailyClaim.Ambiguous;
                }
                if(!focus.Prepare(window,p.Id,log))return attempted?DailyClaim.Attempted:NotForeground;
                activated=window;
                if(openOnly)return 20;
            } else if(IsIconic(window)){log("窗口已最小化，静默读取不恢复");break;}
            IntPtr render=Renderer(p,window);
            if(render==IntPtr.Zero) {
                if(!waitingRenderer)log("等待渲染窗口");
                waitingRenderer=true;
                continue;
            }
            waitingRenderer=false;
            if(bound!=IntPtr.Zero && bound!=render)return step==3 ? DailyClaim.Sent : DailyClaim.Ambiguous;
            try {
                Snapshot view;
                long start=clock.ElapsedMilliseconds;
                log("开始读取页面，步骤 "+step);
                if(!ReadWithin(()=>ReadView(render,buddy),visibleOnly?2500:5000,out view,()=>{
                    if(NeedsFocus(visibleOnly,step) && !InFront(window))focus.Lost();
                })) {
                    log("读取页面超时");
                    if(step==3)return DailyClaim.Sent;
                    if(visibleOnly || ++timeouts>=2)return attempted?DailyClaim.Attempted:18;
                    continue;
                }
                log("页面控件数 "+(view==null?0:view.size)+"，耗时 "+(clock.ElapsedMilliseconds-start)+" ms");
                if(view==null)continue;
                if(NeedsFocus(visibleOnly,step) && (!focus.Ready || !InFront(window))) {
                    log("读取期间失焦，丢弃本次页面");focus.Lost();continue;
                }
                string next=DailyClaim.Next(buddy,view.labels.ToArray(),view.actions.ToArray(),step);
                if(view.truncated){log("页面控件树超出读取上限");return DailyClaim.Ambiguous;}
                if(view.size<3) continue;
                readable=true;
                if(next=="#login"){log("需要登录或验证");return DailyClaim.Login;}
                if(next=="#ambiguous"){log("签到状态或控件不唯一");return DailyClaim.Ambiguous;}
                if(next=="#done" || view.dailyConfirmed || (buddy && step==3 && view.rewardReceived && !hadReceipt)) {
                    int result=step==3?DailyClaim.Confirmed:DailyClaim.Already;
                    log(step==3?"确认领取成功":"确认今日已领");
                    if(ShouldClose(mode,result,launcher!=null) && window==activated && day==Assistant.Day)
                        CloseAfterReceipt(buddy,launcher,p,window,render);
                    return result;
                }
                // 新版左下角轮播可独立于账户菜单，分页圆点只切换卡片。
                if(buddy && step!=3 && !view.labels.Contains("领取今日礼包") && !view.labels.Exists(DailyClaim.CompletionLabel)) {
                    string route=CardRoute(step,next,view.labels.Contains("退出登录") || view.labels.Contains("积分余额"),
                        view.dailyCardButton!=null,view.stationDot!=null,view.stationActive,rotated);
                    if(route=="立即领取") {
                        view.actions.Add(route);view.targets.Add(view.dailyCardButton);
                    } else if(route=="Buddy加油站" && route!=next) {
                        view.actions.Add(route);view.targets.Add(view.stationDot);
                    }
                    next=route;
                }
                if(!buddy && view.signButton!=null && step!=3 && !view.dailyConfirmed) {
                    view.actions.Add("签到");view.targets.Add(view.signButton);
                    next="签到";
                }
                if(!buddy && next=="每日签到" && step==2)next="#wait";
                bool final=IsSubmission(buddy,next);
                if(final && readOnly)return attempted?DailyClaim.Attempted:DailyClaim.Available;
                if(visibleOnly){log("当前页面未显示明确回执");break;}
                if(next=="#wait"){
                    if(++scans>=5 && step!=3 && clock.ElapsedMilliseconds>(step==0?30000:10000))break;
                    continue;
                }
                int index=view.actions.IndexOf(next);
                if(index<0||index!=view.actions.LastIndexOf(next)) return DailyClaim.Ambiguous;
                IAccessible button=view.targets[index];
                int role=Convert.ToInt32(button.get_accRole(0));
                if((Convert.ToInt32(button.get_accState(0)) & 0x18001)!=0 || TargetWindow(p,buddy)!=window ||
                   Renderer(p,window)!=render) return DailyClaim.Ambiguous;
                string actual=(button.get_accName(0)??"").Trim();
                if(!(next=="用户头像" && role==(buddy?57:43)) && actual!=next &&
                    !(buddy && role==43 && StationName(actual)==next))return DailyClaim.Ambiguous;
                // 失焦后重读页面，不复用旧按钮。提交后的回执检查不执行任何操作。
                if(step==3)return DailyClaim.Sent;
                if(clock.ElapsedMilliseconds>=limit)return attempted?DailyClaim.Attempted:18;
                if(!InFront(window)){log("操作前失焦，丢弃本次页面");focus.Lost();continue;}
                log(final?"准备提交领取":next=="用户头像"?"准备打开账户菜单":"准备进入签到页");
                bound=render;
                if(final) {
                    if(readOnly || day!=Assistant.Day)return DailyClaim.Attempted;
                    if(next=="立即领取" && !StillDailyCard(view.stationDot)){rotated=false;continue;}
                    bool lost=false;
                    if(!DailyClaim.Reserve(marker,day,()=>{lost=!InFront(window);return !lost;})) {
                        if(lost){log("提交前失焦，已撤销预留");focus.Lost();continue;}
                        return DailyClaim.Attempted;
                    }
                    hadReceipt=view.rewardReceived;
                    step=3;limit=clock.ElapsedMilliseconds+8500;
                } else {
                    if(!InFront(window)){focus.Lost();continue;}
                    if(next=="Buddy加油站" && view.targets[index]==view.stationDot)rotated=true;
                    step=next=="Buddy 加油站"||next=="Buddy加油站"||next=="每日签到"||(step==1 && next=="用户头像")?2:1;
                }
                scans=0;
                try{button.accDoDefaultAction(0);}catch{log("按钮调用未确认");return final?DailyClaim.Sent:DailyClaim.Unknown;}
                log(final?"已调用领取，等待回执":"已调用导航按钮");
            } catch(COMException e) {log("读取失败 "+e.ErrorCode);continue;}
              catch(InvalidOperationException){return step==3?DailyClaim.Sent:DailyClaim.Ambiguous;}
            }
        }
        if(!visibleOnly)log(step==3?"未收到明确回执，不再提交":missingAgent?"未找到 Agent":readable?"未识别到签到按钮":"未读到有效页面");
        return step==3?DailyClaim.Sent:(attempted?DailyClaim.Attempted:missingAgent?MissingAgent:readable?DailyClaim.Unknown:21);
    }
}
