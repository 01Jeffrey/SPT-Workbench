using ControlzEx.Theming;
using ReleaseChecker.GitHub;
using SPT_AKI_Profile_Editor.Classes;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;

namespace SPT_AKI_Profile_Editor.Helpers
{
    public interface IApplicationManager
    {
        public RelayCommand CloseApplication { get; }

        public void OpenContainerWindow(InventoryItem item, CharacterInventory inventory, bool editingAllowed);

        public void OpenWeaponBuildWindow(InventoryItem item, CharacterInventory inventory, bool removeAllowed);

        public void CloseItemViewWindows(List<string> idsList = null);

        public void ChangeTheme();

        public void OpenUrl(string url);

        public bool CheckProcess(string name = null, string path = null);

        public Task<GitHubRelease> CheckUpdate();

        public string GetAppTitleWithVersion();

        public IEnumerable<AccentItem> GetColorSchemes();

        public void DeleteLocalizations();

        public void DeleteSettings();

        public void RestartApplication();
    }

    public class ApplicationManager : IApplicationManager
    {
        private static readonly GitHubChecker gitHubChecker = new(AppData.AppSettings.repoAuthor, AppData.AppSettings.repoName);

        public RelayCommand CloseApplication => new(obj => Application.Current.Shutdown());

        public void OpenContainerWindow(InventoryItem item, CharacterInventory inventory, bool editingAllowed)
        {
            if (CheckForOpenedWindow(item.Id))
                return;
            ContainerWindow containerWindow = new(item, inventory, editingAllowed);
            containerWindow.Show();
        }

        public void OpenWeaponBuildWindow(InventoryItem item, CharacterInventory inventory, bool removeAllowed)
        {
            if (CheckForOpenedWindow(item.Id))
                return;
            WeaponBuildWindow weaponBuildWindow = new(item, inventory, removeAllowed);
            weaponBuildWindow.Show();
        }

        public void CloseItemViewWindows(List<string> idsList = null)
        {
            // Skipping in nUnit tests
            if (Application.Current == null)
                return;
            Application.Current.Dispatcher.Invoke(() =>
            {
                foreach (Window window in Application.Current.Windows)
                    if (window is ItemViewWindow containerWindow && (idsList == null || idsList.Contains(containerWindow.ItemId)))
                        containerWindow.Close();
            });
        }

        public void ChangeTheme() => ThemeManager.Current.ChangeTheme(Application.Current, AppData.AppSettings.ColorScheme);

        public void OpenUrl(string url)
        {
            ProcessStartInfo link = new(url)
            {
                UseShellExecute = true
            };
            Process.Start(link);
        }

        public bool CheckProcess(string name = null, string path = null)
        {
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(path))
            {
                string serverPath = AppData.AppSettings.ServerPath;
                if (string.IsNullOrEmpty(serverPath))
                    return false;
                string runtime = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                    Path.Combine(serverPath, AppData.AppSettings.ServerDirectory ?? string.Empty)));
                string gameRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverPath));
                string parentRoot = Path.GetDirectoryName(runtime);

                foreach (string procName in new[] { "Server", "SPT.Server", "EscapeFromTarkov" })
                {
                    foreach (var p in Process.GetProcessesByName(procName))
                    {
                        using (p)
                        {
                            string exe;
                            try { exe = p.MainModule?.FileName; }
                            catch { continue; }
                            if (string.IsNullOrEmpty(exe)) continue;
                            string dir = Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(exe) ?? string.Empty);
                            if (procName == "EscapeFromTarkov")
                            {
                                if (string.Equals(dir, gameRoot, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(dir, runtime, StringComparison.OrdinalIgnoreCase)
                                    || (!string.IsNullOrEmpty(parentRoot) && string.Equals(dir, parentRoot, StringComparison.OrdinalIgnoreCase)))
                                    return true;
                            }
                            else if (string.Equals(dir, runtime, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
                return false;
            }

            if (string.IsNullOrEmpty(name))
                name = Path.GetFileNameWithoutExtension(AppData.AppSettings.FilesList[SPTServerFile.serverexe]);
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(AppData.AppSettings.ServerPath, AppData.AppSettings.FilesList[SPTServerFile.serverexe]);
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    try
                    {
                        if (string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { }
                }
            }
            return false;
        }

        public async Task<GitHubRelease> CheckUpdate()
        {
            try
            {
                var currentVersion = GetVersion();
                var latestRelease = await gitHubChecker.GetLatestReleaseAsync(true);
                if (latestRelease != null && new Version(latestRelease.Tag) > currentVersion)
                    return latestRelease;
                Logger.Log($"No updates available");
                return null;
            }
            catch (Exception ex)
            {
                Logger.Log($"UpdatesChecker error : {ex.Message}");
                return null;
            }
        }

        public string GetAppTitleWithVersion()
        {
            return "SPT 综合修改器  ·  SPT 5.0.0";
        }

        public IEnumerable<AccentItem> GetColorSchemes() => ThemeManager.Current.Themes
            .OrderBy(x => x.DisplayName)
            .Select(x => new AccentItem(x));

        public void DeleteLocalizations() => Directory.Delete(AppData.AppLocalization.localizationsDir, true);

        public void DeleteSettings() => File.Delete(AppData.AppSettings.configurationFile);

        public void RestartApplication()
        {
            System.Windows.Forms.Application.Restart();
            Environment.Exit(0);
        }

        private static bool CheckForOpenedWindow(string itemId)
        {
            foreach (Window window in Application.Current.Windows)
                if (window is ItemViewWindow openedWindow && openedWindow.ItemId == itemId)
                    return openedWindow.Activate();
            return false;
        }

        private static Version GetVersion() => Assembly.GetExecutingAssembly().GetName().Version;
    }
}
