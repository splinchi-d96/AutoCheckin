using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

// 只通过当前用户会话内、安装目录匹配的客户端访问可见控件。
// 不发送鼠标或键盘输入，不从编辑器、聊天正文或网页文本提取点击位置。
public static class DailyClaim
{
    public const int Unknown = 10, Already = 11, Sent = 12, Confirmed = 13,
                     Attempted = 14, Login = 15, Ambiguous = 16, Error = 17, Available = 19;
    static readonly string[] Avatars = { "头像", "用户头像", "个人头像", "用户菜单", "账号菜单", "账户菜单", "账户", "Accounts", "Profile" };
    static readonly string[] TodayDone = { "今日已签到", "今天已签到", "今日已领", "今天已领取", "今日已领取", "今日礼包已领取", "已领取今日礼包", "今日签到已完成", "今日签到成功" };
    static readonly string[] Done = { "已签到", "签到成功", "签到成功！" };
    static readonly string[] LoginHints = { "请先登录", "扫码登录", "登录已过期", "请重新登录", "安全验证", "请完成验证" };
    static readonly string[] AccountHints = { "积分余额", "积分明细", "套餐", "退出登录", "账户管理", "账号管理", "管理订阅", "切换账号", "订阅管理" };
    static readonly string[] GiftHints = { "Buddy 加油站", "Buddy加油站", "连续签到", "每日签到", "签到规则", "签到领积分", "签到活动", "活动规则" };
    static readonly string[] Stations = { "Buddy 加油站", "Buddy加油站" };
    const string Gift = "领取今日礼包", Sign = "每日签到";
    static bool Has(HashSet<string> seen, string[] choices) { return seen.Overlaps(choices); }

    // 读取单次界面快照。只有目标为唯一可操作控件时，后续才会调用 Invoke。
    public static string Next(bool buddy, string[] labels, string[] actions, int step)
    {
        var seen = new HashSet<string>(labels, StringComparer.Ordinal);
        if (Has(seen, LoginHints)) return "#login";
        bool context = step == 3 || (buddy ? (step == 2 || Has(seen, GiftHints)) : Has(seen, AccountHints));
        bool explicitToday=Has(seen,TodayDone);
        if ((Has(seen, Done) || explicitToday) && context) {
            // 日历中可能包含过去几天的“已签到”，不可据此覆盖今天可领取的按钮。
            if (step != 3 && Array.IndexOf(actions, buddy ? Gift : Sign) >= 0) return "#ambiguous";
            if (buddy && step != 3 && seen.Contains("已签到") && !explicitToday)
                return "#wait";
            return "#done";
        }
        if (step == 3 || Has(seen, Done) || explicitToday) return "#wait";
        string claim = buddy ? Gift : Sign;
        if (Array.IndexOf(actions, claim) != Array.LastIndexOf(actions, claim)) return "#ambiguous";
        if (buddy && Array.IndexOf(actions, Stations[0]) >= 0 && Array.IndexOf(actions, Stations[1]) >= 0)
            return "#ambiguous";
        if (seen.Contains(claim) && (buddy ? (step == 2 || Has(seen, GiftHints)) : Has(seen, AccountHints)))
            return Array.IndexOf(actions, claim) >= 0 ? claim : "#wait";
        if (buddy && step < 2)
            foreach (string station in Stations)
                if (Array.IndexOf(actions, station) >= 0) return station;
        if (step == 0 && !seen.Contains(claim) && !(buddy && Has(seen, Stations) && Has(seen, AccountHints))) {
            string found = null;
            foreach (string action in actions) {
                if (Array.IndexOf(Avatars, action) < 0) continue;
                if (found != null) return "#ambiguous";
                found = action;
            }
            if (found != null) return found;
        }
        return "#wait";
    }


    internal static bool CompletionLabel(string label) {
        return Array.IndexOf(TodayDone,label)>=0 || Array.IndexOf(Done,label)>=0;
    }
    internal static bool IsLabel(string label) {
        if(label==Gift || label==Sign)return true;
        foreach(var words in new[]{Avatars,TodayDone,Done,LoginHints,AccountHints,GiftHints})
            if(Array.IndexOf(words,label)>=0)return true;
        return false;
    }
    internal static Process FindClient(bool buddy, string executable)
    {
        Process match = null;
        int session = Process.GetCurrentProcess().SessionId;
        string root = Path.GetDirectoryName(executable);
        foreach (Process p in Process.GetProcessesByName(buddy ? "WorkBuddy-app" : "Trae CN")) {
            try {
                if (p.SessionId != session || p.MainWindowHandle == IntPtr.Zero) continue;
                string path = p.MainModule.FileName;
                bool valid = String.Equals(path, executable, StringComparison.OrdinalIgnoreCase);
                if (buddy)
                    valid = string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(path)),
                                          Path.Combine(root, "versions"), StringComparison.OrdinalIgnoreCase);
                if (!valid) continue;
                if (match != null) throw new InvalidOperationException("Multiple windows");
                match = p;
            } catch (System.ComponentModel.Win32Exception) { continue; }
        }
        return match;
    }


    // 在调用客户端之前落盘。即使调用超时，也不盲目重试。
    public static bool Reserve(string path, string day, Func<bool> stillReady=null)
    {
        using (var stream = new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(day);
            byte[] old = null;
            if (stream.Length != 0) {
                old = new byte[bytes.Length];
                if (stream.Length != bytes.Length || stream.Read(old,0,old.Length) != old.Length) return false;
                string last = System.Text.Encoding.ASCII.GetString(old);
                DateTime parsed;
                if (!DateTime.TryParseExact(last, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                      System.Globalization.DateTimeStyles.None, out parsed) || String.CompareOrdinal(last, day) >= 0) return false;
            }
            stream.Position = 0;
            stream.Write(bytes,0,bytes.Length);
            stream.Flush(true);
            // 写盘时失焦且尚未调用按钮，在同一把文件锁下还原原记录。
            if(stillReady!=null && !stillReady()){
                stream.Position=0;
                if(old==null)stream.SetLength(0);
                else stream.Write(old,0,old.Length);
                stream.Flush(true);
                return false;
            }
            return true;
        }
    }

}
