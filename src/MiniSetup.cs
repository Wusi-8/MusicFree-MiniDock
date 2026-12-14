// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class MiniSetup
{
    internal const string Player = "MusicFree.exe";
    internal const string Helper = "MusicFreeMini.exe";
    private const string Title = "MusicFree MiniDock · 音乐小窗";
    private static readonly string Home = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicFreeMiniDock");
    private static readonly string[] Folders = {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs)
    };

    internal static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Valid(string file)
    {
        try
        {
            if (string.IsNullOrEmpty(file) || file.StartsWith(@"\\") ||
                !Path.IsPathRooted(file) || !Same(Path.GetFileName(file), Player) ||
                !File.Exists(file)) return false;
            string app = Path.Combine(Path.GetDirectoryName(file), "resources", "app.asar");
            return File.Exists(app) && Same(FileVersionInfo.GetVersionInfo(file).ProductName, "MusicFree");
        }
        catch { return false; }
    }

    private static string LinkTarget(string link)
    {
        if (!File.Exists(link)) return null;
        try { return Shortcut(link, null, null); } catch { return null; }
    }

    // Work on the current user's .lnk only. Never follow a link with custom arguments.
    internal static string Shortcut(string file, string target, string icon)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        try
        {
            dynamic link = shell.CreateShortcut(file);
            try
            {
                if (!string.IsNullOrWhiteSpace((string)link.Arguments)) return null;
                if (target != null)
                {
                    link.TargetPath = target;
                    if (icon != null)
                    {
                        link.IconLocation = icon + ",0";
                        link.WorkingDirectory = Path.GetDirectoryName(icon);
                        link.Description = Title;
                    }
                    link.Save();
                }
                return link.TargetPath;
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private static IEnumerable<string> RegistryPaths()
    {
        var results = new List<string>();
        foreach (RegistryHive hive in new[]{RegistryHive.CurrentUser, RegistryHive.LocalMachine})
        foreach (RegistryView view in new[]{RegistryView.Registry64, RegistryView.Registry32})
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                {
                    const string prefix = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
                    using (var key = root.OpenSubKey(prefix + @"App Paths\MusicFree.exe"))
                        if (key != null) results.Add(Convert.ToString(key.GetValue("")).Trim('"'));
                    using (var list = root.OpenSubKey(prefix + "Uninstall"))
                    {
                        if (list == null) continue;
                        foreach (string k in list.GetSubKeyNames())
                        {
                            using (var key = list.OpenSubKey(k))
                            {
                                if (key == null || !Convert.ToString(key.GetValue("DisplayName"))
                                    .StartsWith("MusicFree", StringComparison.OrdinalIgnoreCase)) continue;
                                var dir = Convert.ToString(key.GetValue("InstallLocation")).Trim('"');
                                if (dir.Length > 0) results.Add(Path.Combine(dir,Player));
                                var icon = Convert.ToString(key.GetValue("DisplayIcon"));
                                int end = icon.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
                                if (end > 0) results.Add(icon.Substring(0,end+4).Trim('"'));
                            }
                        }
                    }
                }
            }
            catch { /* Other independent sources may still work. */ }
        }
        return results;
    }

    private static IEnumerable<string> Candidates()
    {
        var running = new List<string>();
        foreach (var proc in Process.GetProcessesByName("MusicFree"))
        {
            using (proc) { try { running.Add(proc.MainModule.FileName); } catch { } }
        }
        foreach (var exe in running) yield return exe;
        string here = AppDomain.CurrentDomain.BaseDirectory;
        yield return Path.Combine(here,Player);
        if (Same(new DirectoryInfo(here).Name,"resources"))
            yield return Path.GetFullPath(Path.Combine(here,"..",Player));
        foreach (var dir in new[]{Folders[0],Folders[1],
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)})
        {
            if (string.IsNullOrEmpty(dir)) continue;
            foreach (var link in new[]{"MusicFree.lnk",@"MusicFree\MusicFree.lnk"})
            {
                string path = LinkTarget(Path.Combine(dir,link));
                if (string.IsNullOrEmpty(path)) continue;
                yield return path;
                if (path.EndsWith(@"\resources\MusicFreeMini.exe",StringComparison.OrdinalIgnoreCase))
                    yield return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path),"..",Player));
            }
        }
        foreach (string file in RegistryPaths()) yield return file;
        foreach (var folder in new[]{Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
        {
            string root = Environment.GetFolderPath(folder);
            if (root.Length == 0) continue;
            yield return Path.Combine(root,"MusicFree",Player);
            yield return Path.Combine(root,"Programs","MusicFree",Player);
        }
        foreach (var drive in DriveInfo.GetDrives())
            if (drive.DriveType == DriveType.Fixed)
                yield return Path.Combine(drive.RootDirectory.FullName,"MusicFree",Player);
    }

    internal static string Find(string saved, IEnumerable<string> candidates, Func<string,bool> validate)
    {
        if (validate(saved)) return saved;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in candidates)
            if (!string.IsNullOrEmpty(path) && seen.Add(path) && validate(path)) return path;
        return null;
    }

    private static string Saved(string home)
    {
        string file = Path.Combine(home,"player.txt");
        return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
    }

    internal static string Detect()
    {
        return Find(Saved(Home), Candidates(), Valid);
    }

    internal static string ResolvePlayer()
    {
        string path = Detect();
        if (path == null)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "未找到播放器，请选择已安装的 MusicFree.exe / Locate MusicFree.exe";
                dlg.Filter = "MusicFree|MusicFree.exe";
                if (dlg.ShowDialog() != DialogResult.OK) return null;
                path = dlg.FileName;
                if (!Valid(path)) throw new InvalidDataException("无法识别 MusicFree 桌面版 / Invalid MusicFree installation.");
            }
        }
        if (Same(Application.ExecutablePath,Path.Combine(Home,Helper)) && !Same(Saved(Home),path))
            File.WriteAllText(Path.Combine(Home,"player.txt"),path);
        return path;
    }

    private static bool EqualFile(string a,string b)
    {
        if (!File.Exists(b) || new FileInfo(a).Length != new FileInfo(b).Length) return false;
        byte[] x = File.ReadAllBytes(a), y = File.ReadAllBytes(b);
        for (int i=0; i<x.Length;i++) if (x[i]!=y[i]) return false;
        return true;
    }

    // Mark only shortcuts that we create or retarget. Unrelated shortcuts stay untouched.
    internal static int Install(string source, string home, string player, string[] folders)
    {
        Directory.CreateDirectory(home);
        string exe = Path.Combine(home,Helper);
        string record = Path.Combine(home,"player.txt");
        if (File.Exists(exe) && !File.Exists(record) && !EqualFile(source,exe))
            throw new IOException("已有同名文件 / Unexpected file: " + exe);
        if (!EqualFile(source,exe))
        {
            string tmp = Path.Combine(home,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                File.Copy(source,tmp);
                if (File.Exists(exe)) File.Replace(tmp,exe,null);
                else File.Move(tmp,exe);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        File.WriteAllText(record,player);
        int count=0;
        for (int i=0;i<folders.Length;i++)
        {
            string dir = folders[i];
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            string marker = Path.Combine(home,"link"+i+".txt");
            string normal = Path.Combine(dir,"MusicFree.lnk");
            string extra = Path.Combine(dir,"MusicFree MiniDock.lnk");
            try
            {
                string current = LinkTarget(normal);
                if (Same(current,exe) || Same(LinkTarget(extra),exe)) { count++; continue; }
                if (Same(current,player))
                {
                    File.WriteAllText(marker,"restore");
                    Shortcut(normal,exe,null);
                    if (Same(LinkTarget(normal),exe)) count++;
                }
                else if (!File.Exists(extra))
                {
                    File.WriteAllText(marker,"created");
                    Shortcut(extra,exe,player);
                    if (Same(LinkTarget(extra),exe)) count++;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (COMException) { }
        }
        if (count == 0) throw new IOException("无法创建快捷方式 / Cannot create shortcuts. " + exe);
        return count;
    }

    internal static void Uninstall(string home,string[] folders)
    {
        string player=Saved(home);
        if (string.IsNullOrEmpty(player) || !Same(Path.GetFileName(player),Player)) return;
        string exe=Path.Combine(home,Helper);
        // Check the file before touching any shortcuts. Never stop a running player.
        if (File.Exists(exe))
            using (File.Open(exe,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { }
        for (int i=0;i<folders.Length;i++)
        {
            string marker = Path.Combine(home,"link"+i+".txt");
            if (!File.Exists(marker)) continue;
            if (string.IsNullOrEmpty(folders[i]) || !Directory.Exists(folders[i]))
                throw new DirectoryNotFoundException("Shortcut folder is unavailable.");
            bool created=File.ReadAllText(marker)=="created";
            string path=Path.Combine(folders[i],created ? "MusicFree MiniDock.lnk" : "MusicFree.lnk");
            if (File.Exists(path) && Same(Shortcut(path,null,null),exe))
            {
                if (created) File.Delete(path);
                else Shortcut(path,player,null);
            }
            File.Delete(marker);
        }
        if (File.Exists(exe)) File.Delete(exe);
        File.Delete(Path.Combine(home,"player.txt"));
        if (Directory.GetFileSystemEntries(home).Length==0) Directory.Delete(home);
    }

    internal static int Run(string action)
    {
        try
        {
            if (action == "--uninstall")
            {
                if (Same(Application.ExecutablePath,Path.Combine(Home,Helper)))
                    throw new IOException("请从解压目录运行卸载脚本。 / Run Uninstall from the extracted package.");
                Uninstall(Home,Folders);
                MessageBox.Show("小窗已卸载，保留个人设置。 / Removed. Preferences kept.",Title);
                return 0;
            }
            if (action != "--install") return 2;
            string player=ResolvePlayer();
            if (player==null) return 1;
            Install(Application.ExecutablePath,Home,player,Folders);
            using (Process launched=Process.Start(new ProcessStartInfo(Path.Combine(Home,Helper))
                {UseShellExecute=false,WorkingDirectory=Home})) { }
            return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show("操作未完成。如果小窗正在运行，请先退出小窗后重试。\n" +
                "Could not finish. If MiniDock is running, exit it and try again.\n\n"+e.Message,
                Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
