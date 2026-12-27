using Microsoft.Win32;
using System;
using System.IO;
using System.Security;

/// <summary>从本机注册信息定位客户端。注册表字符串仅用作文件路径，绝不执行其中的参数。</summary>
internal static class ClientPaths
{
    static readonly string[] Products = { "WorkBuddy", "Trae CN" };

    internal static string FileName(int index) { return Products[index] + ".exe"; }

    internal static string Validate(int index, string candidate)
    {
        if (String.IsNullOrWhiteSpace(candidate)) return null;
        try
        {
            string path = Environment.ExpandEnvironmentVariables(candidate.Trim());
            int comma = path.LastIndexOf(',');
            int icon;
            if (comma > 0 && Int32.TryParse(path.Substring(comma + 1), out icon))
                path = path.Substring(0, comma);
            path = path.Trim().Trim('"');
            // 拒绝相对路径、网络共享、带命令参数和不匹配的程序。
            if (path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                !Char.IsLetter(path[0]) || path.IndexOf('"') >= 0) return null;
            path = Path.GetFullPath(path);
            if (!String.Equals(Path.GetFileName(path), FileName(index), StringComparison.OrdinalIgnoreCase))
                return null;
            if (new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed) return null;
            return File.Exists(path) ? path : null;
        }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }
    }

    static string FindRegistered(int index, RegistryHive hive, RegistryView view)
    {
        const string prefix = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
        try
        {
            using (var root = RegistryKey.OpenBaseKey(hive, view))
            {
                using (var app = root.OpenSubKey(prefix + @"App Paths\" + FileName(index)))
                {
                    string path = Validate(index, app == null ? null : app.GetValue(null) as string);
                    if (path != null) return path;
                }
                using (var list = root.OpenSubKey(prefix + "Uninstall"))
                {
                    if (list == null) return null;
                    foreach (var key in list.GetSubKeyNames())
                    using (var entry = list.OpenSubKey(key))
                    {
                        if (entry == null) continue;
                        string name = entry.GetValue("DisplayName") as string;
                        if (name == null || !(name + " ").StartsWith(Products[index] + " ", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string path = Validate(index, entry.GetValue("DisplayIcon") as string);
                        if (path != null) return path;
                        string dir = entry.GetValue("InstallLocation") as string;
                        if (String.IsNullOrWhiteSpace(dir)) continue;
                        path = Validate(index, dir.Trim().Trim('"').TrimEnd('\\') + "\\" + FileName(index));
                        if (path != null) return path;
                    }
                }
            }
        }
        catch (SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        return null;
    }

    internal static string Find(int index)
    {
        string manual = Assistant.Read("path-" + Assistant.ids[index]);
        if (manual.Length > 0) return Validate(index, manual);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            string path = FindRegistered(index, hive, view);
            if (path != null) return path;
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (string dir in new[] {
            Path.Combine(local, "Programs"), local,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            string path = Validate(index, Path.Combine(dir, Products[index], FileName(index)));
            if (path != null) return path;
        }
        return null;
    }
}
