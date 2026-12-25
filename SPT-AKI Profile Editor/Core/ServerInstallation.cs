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
            if (!Directory.Exists(runtime))
                throw new InvalidOperationException($"服务端目录不存在（{runtime}），请检查设置中的游戏目录和服务端子目录。");

            string serverDll = FindServerDll(runtime, "SPT.Server.dll", "SPT.Server");
            string coreDll = FindServerDll(runtime, "SPTarkov.Server.Core.dll", "SPTarkov.Server.Core");
            if (serverDll == null || coreDll == null)
                throw new InvalidOperationException(
                    $"未在服务端目录（{runtime}）中找到 SPT 服务端核心程序集（SPT.Server.dll / SPTarkov.Server.Core.dll），请检查设置中的游戏目录和服务端子目录。");

            string rawVersion = FileVersionInfo.GetVersionInfo(serverDll).ProductVersion
                ?? FileVersionInfo.GetVersionInfo(coreDll).ProductVersion;
            string version = rawVersion?.Split('-', '+')[0];
            if (version != "5.0.0")
                throw new InvalidOperationException(
                    $"检测到当前服务端版本为 {version ?? "未知"}，此整合版仅支持 SPT 5.0.0。");
        }

        private static string FindServerDll(string runtime, string expectedName, string productMarker)
        {
            string direct = Path.Combine(runtime, expectedName);
            if (File.Exists(direct)) return direct;
            try
            {
                foreach (string dll in Directory.EnumerateFiles(runtime, "*.dll"))
                {
                    var vi = FileVersionInfo.GetVersionInfo(dll);
                    string meta = $"{vi.OriginalFilename}|{vi.InternalName}|{vi.ProductName}";
                    if (meta.Contains(productMarker, StringComparison.OrdinalIgnoreCase))
                        return dll;
                }
            }
            catch { }
            return null;
        }

        public static bool IsServerOrClientRunning(string runtime, string gameRoot)
        {
            string normRuntime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runtime));
            string normGameRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
            string parentRoot = Path.GetDirectoryName(normRuntime);

            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    string exe;
                    try { exe = process.MainModule?.FileName; }
                    catch { continue; }
                    if (string.IsNullOrEmpty(exe)) continue;
                    string dir = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(exe) ?? string.Empty);

                    bool inRuntime = string.Equals(dir, normRuntime, StringComparison.OrdinalIgnoreCase);
                    bool inClientArea = inRuntime
                        || string.Equals(dir, normGameRoot, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrEmpty(parentRoot) && string.Equals(dir, parentRoot, StringComparison.OrdinalIgnoreCase));
                    if (!inRuntime && !inClientArea) continue;

                    if (inRuntime && (DefaultValues.IsSptServerExecutable(exe)
                        || string.Equals(Path.GetFileName(exe), "Server.exe", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetFileName(exe), "SPT.Server.exe", StringComparison.OrdinalIgnoreCase)))
                        return true;

                    if (inClientArea && DefaultValues.IsTarkovClientExecutable(exe))
                        return true;
                }
            }
            return false;
        }

        public static void EnsureStopped(string runtime)
        {
            if (!string.Equals(Current(), runtime, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("游戏目录已切换，请重新载入。");
            if (IsServerOrClientRunning(runtime, AppData.AppSettings.ServerPath))
                throw new IOException("请先关闭游戏和 SPT 服务端，再写入或还原。");
        }
    }
}
