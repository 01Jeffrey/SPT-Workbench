using SPT_AKI_Profile_Editor.Core.HelperClasses;
using System;
using System.Diagnostics;
using System.IO;

namespace SPT_AKI_Profile_Editor.Core
{
    internal static class ServerInstallation
    {
        public static string Current()
        {
            var settings = AppData.AppSettings;
            if (string.IsNullOrWhiteSpace(settings.ServerPath))
                throw new InvalidOperationException("请在设置中选择 SPT 5.0.0 游戏目录。");
            string runtime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                Path.Combine(settings.ServerPath, settings.ServerDirectory)));
            Validate(runtime);
            var items = Path.GetFullPath(Path.Combine(settings.ServerPath, settings.FilesList[SPTServerFile.items]));
            if (!string.Equals(items, Path.Combine(runtime, "SPT_Data", "database", "templates", "items.json"),
                               StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("仓库和物品数值页的数据库路径不一致，请重新选择游戏目录。");
            return runtime;
        }

        public static void Validate(string runtime)
        {
            string dll = Path.Combine(runtime, "SPT.Server.dll");
            string version = File.Exists(dll) ? FileVersionInfo.GetVersionInfo(dll).ProductVersion : null;
            if (version?.Split('-', '+')[0] != "5.0.0" || !File.Exists(Path.Combine(runtime, "SPTarkov.Server.Core.dll")))
                throw new InvalidOperationException("此整合版仅适用于 SPT 5.0.0。请确认设置中的游戏目录和服务端目录。");
        }

        public static void EnsureStopped(string runtime)
        {
            if (!string.Equals(Current(), runtime, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("游戏目录已切换，请重新载入。");
            foreach (string name in new[] { "Server", "SPT.Server", "EscapeFromTarkov" })
            {
                string folder = name == "EscapeFromTarkov" ? Path.GetDirectoryName(runtime) : runtime;
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        string exe;
                        try { exe = process.MainModule?.FileName; }
                        catch (InvalidOperationException) { continue; } // Process already exited.
                        if (string.Equals(Path.GetDirectoryName(exe), folder, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("请先关闭游戏和 SPT 服务端，再写入或还原。");
                    }
                }
            }
        }
    }
}
