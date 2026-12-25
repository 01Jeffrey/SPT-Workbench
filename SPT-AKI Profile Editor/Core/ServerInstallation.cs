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
                Path.Combine(settings.ServerPath, settings.ServerDirectory ?? string.Empty)));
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
            string coreDll = Path.Combine(runtime, "SPTarkov.Server.Core.dll");
            if (!Directory.Exists(runtime) || !File.Exists(dll) || !File.Exists(coreDll))
                throw new InvalidOperationException(
                    $"未在服务端目录（{runtime}）中找到 SPT 服务端核心文件（SPT.Server.dll / SPTarkov.Server.Core.dll），请检查设置中的游戏目录和服务端子目录。");

            string rawVersion = FileVersionInfo.GetVersionInfo(dll).ProductVersion;
            string version = rawVersion?.Split('-', '+')[0];
            if (version != "5.0.0")
                throw new InvalidOperationException(
                    $"检测到当前服务端版本为 {version ?? "未知"}，此整合版仅支持 SPT 5.0.0。");
        }

        public static void EnsureStopped(string runtime)
        {
            if (!string.Equals(Current(), runtime, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("游戏目录已切换，请重新载入。");
            string gameRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppData.AppSettings.ServerPath));
            string parentRoot = Path.GetDirectoryName(runtime);
            foreach (string name in new[] { "Server", "SPT.Server", "EscapeFromTarkov" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        string exe;
                        try { exe = process.MainModule?.FileName; }
                        catch { continue; }
                        if (string.IsNullOrEmpty(exe)) continue;
                        string dir = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(exe) ?? string.Empty);
                        bool match = name == "EscapeFromTarkov"
                            ? string.Equals(dir, gameRoot, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(dir, runtime, StringComparison.OrdinalIgnoreCase)
                              || (!string.IsNullOrEmpty(parentRoot) && string.Equals(dir, parentRoot, StringComparison.OrdinalIgnoreCase))
                            : string.Equals(dir, runtime, StringComparison.OrdinalIgnoreCase);
                        if (match)
                            throw new IOException("请先关闭游戏和 SPT 服务端，再写入或还原。");
                    }
                }
            }
        }
    }
}
