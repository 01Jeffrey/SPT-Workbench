using SPT_AKI_Profile_Editor.Classes;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;

namespace SPT_AKI_Profile_Editor.Views
{
    public class SettingsDialogViewModel(RelayCommand closeCommand,
                                       IDialogManager dialogManager,
                                       IWindowsDialogs windowsDialogs,
                                       IApplicationManager applicationManager,
                                       IHelperModManager helperModManager,
                                       RelayCommand faqCommand,
                                       IWorker worker,
                                       int index = 0) : BindableViewModel
    {
        public static SolidColorBrush SuccessColor => HelperModStatusNameColorConverter.SuccessColor;

        public RelayCommand ResetLocalizations => new(obj => applicationManager.DeleteLocalizations());

        public RelayCommand OpenHowToUseHelperMod => new(obj => OpenUrl(LinksHelper.HelperModManual));

        public IEnumerable<AccentItem> ColorSchemes => applicationManager.GetColorSchemes();

        public RelayCommand CloseCommand { get; } = closeCommand;

        public RelayCommand OpenAppData => new(obj => applicationManager.OpenUrl(DefaultValues.AppDataFolder));

        public RelayCommand ServerSelectHelp => new(obj => dialogManager.OpenServerSelectHelpAsync(AppSettings));

        public RelayCommand QuitCommand => applicationManager.CloseApplication;

        public RelayCommand ResetAndReload => new(async obj =>
        {
            if (obj is RelayCommand command)
            {
                try
                {
                    command.Execute(null);
                    applicationManager.RestartApplication();
                }
                catch (Exception ex)
                {
                    await dialogManager.ShowOkMessageAsync(AppData.AppLocalization.GetLocalizedString("invalid_server_location_caption"),
                                                           ex.Message);
                }
            }
        });

        public RelayCommand ResetSettings => new(obj => applicationManager.DeleteSettings());

        public RelayCommand InstallMod => new(obj => worker.AddTask(ProgressTask(() =>
        {
            HelperModManager.InstallMod();
            UsingModHelper = true;
        })));

        public RelayCommand ReinstallMod => new(obj => worker.AddTask(ProgressTask(() =>
        {
            HelperModManager.RemoveMod();
            HelperModManager.InstallMod();
            OnPropertyChanged(nameof(HelperModManager));
        })));

        public RelayCommand UpdateMod => new(obj => worker.AddTask(ProgressTask(() =>
        {
            HelperModManager.UpdateMod();
            OnPropertyChanged(nameof(HelperModManager));
        })));

        public RelayCommand RemoveMod => new(obj => worker.AddTask(ProgressTask(() =>
        {
            HelperModManager.RemoveMod();
            UsingModHelper = false;
        })));

        public AppSettings AppSettings { get; } = AppData.AppSettings;

        public IHelperModManager HelperModManager { get; } = helperModManager;

        public int SelectedTab
        {
            get => index;
            set
            {
                index = value;
                OnPropertyChanged(nameof(SelectedTab));
            }
        }

        public string CurrentLocalization
        {
            get => AppSettings.Language;
            set
            {
                AppSettings.Language = value;
                OnPropertyChanged(nameof(CurrentLocalization));
                AppLocalization.LoadLocalization(AppSettings.Language);
                OnPropertyChanged(nameof(HelperModManager));
            }
        }

        public bool UsingModHelper
        {
            get => AppSettings.UsingModHelper;
            set
            {
                AppSettings.UsingModHelper = value;
                OnPropertyChanged(nameof(UsingModHelper));
                OnPropertyChanged(nameof(HelperModManager));
            }
        }

        public string ServerPath
        {
            get => AppSettings.ServerPath;
            set
            {
                AppSettings.ServerPath = value;
                OnPropertyChanged(nameof(ServerPath));
                OnPropertyChanged(nameof(ServerPathValid));
                OnPropertyChanged(nameof(ServerHasAccounts));
                OnPropertyChanged(nameof(HelperModManager));
            }
        }

        private string pendingServerPath;

        public string ServerDirectory
        {
            get => AppSettings.ServerDirectory;
            set
            {
                string normalized = AppSettings.NormalizeServerDirectory(value);
                if (AppSettings.ServerDirectory == normalized) return;
                AppSettings.ServerDirectory = normalized;
                AppSettings.LoadProfiles();
                NotifyServerStateChanged();
            }
        }

        public string ColorScheme
        {
            get => AppSettings.ColorScheme;
            set
            {
                AppSettings.ColorScheme = value;
                OnPropertyChanged(nameof(ColorScheme));
                applicationManager.ChangeTheme();
            }
        }

        public bool ServerPathValid => AppSettings.PathIsServerFolder();

        public bool ServerHasAccounts => AppSettings.ServerHaveProfiles();

        public RelayCommand ServerSelect => new(async obj => await ServerSelectDialog());

        public RelayCommand RedetectServerDirectory => new(async obj => await RedetectServerDirectoryAsync());

        public RelayCommand OpenLocalizationEditor
            => new(async obj => await dialogManager.ShowLocalizationEditorDialog(this, (bool)obj));

        private RelayCommand ServerPathEditorRetryCommand => new(async obj =>
        {
            if (obj is IEnumerable<ServerPathEntry> pathList)
            {
                AppSettings.FilesList = pathList.Where(x => x.Key.StartsWith(SPTServerFile.prefix))
                                            .ToDictionary(x => x.Key, y => y.Path);
                AppSettings.DirsList = pathList.Where(x => x.Key.StartsWith(SPTServerDir.prefix))
                                               .ToDictionary(x => x.Key, y => y.Path);
                AppSettings.SyncServerDirectoryFromPaths();
                string target = !string.IsNullOrEmpty(pendingServerPath) ? pendingServerPath : ServerPath;
                if (!string.IsNullOrEmpty(target) && AppSettings.CheckServerPath(target)?.All(x => x.IsFounded) == true)
                {
                    pendingServerPath = null;
                    AppSettings.ServerPath = target;
                    AppSettings.LoadProfiles();
                    AppSettings.Save();
                    NotifyServerStateChanged();
                    return;
                }
                AppSettings.Save();
                NotifyServerStateChanged();
                await ServerSelectDialog();
            }
        });

        private async Task RedetectServerDirectoryAsync()
        {
            if (string.IsNullOrEmpty(ServerPath) || !Directory.Exists(ServerPath))
            {
                await ServerSelectDialog();
                return;
            }
            if (TryApplyDetectedDirectory(ServerPath))
                return;
            pendingServerPath = ServerPath;
            var checkResult = AppSettings.CheckServerPath(ServerPath);
            if (checkResult?.All(x => x.IsFounded) == true)
            {
                AppSettings.LoadProfiles();
                NotifyServerStateChanged();
                return;
            }
            await dialogManager.ShowServerPathEditorDialog(checkResult, ServerPathEditorRetryCommand, faqCommand);
        }

        private async Task ServerSelectDialog()
        {
            string startPath = null;
            if (!string.IsNullOrEmpty(ServerPath) && Directory.Exists(ServerPath))
                startPath = ServerPath;
            var (success, path) = windowsDialogs.FolderBrowserDialog(false,
                                                                     startPath,
                                                                     AppLocalization.GetLocalizedString("server_select"));
            if (success)
            {
                pendingServerPath = path;
                if (TryApplyDetectedDirectory(path))
                    return;

                var checkResult = AppSettings.CheckServerPath(path);
                if (checkResult?.All(x => x.IsFounded) == true)
                {
                    pendingServerPath = null;
                    AppSettings.SyncServerDirectoryFromPaths();
                    ServerPath = path;
                    NotifyServerStateChanged();
                    return;
                }

                await dialogManager.ShowServerPathEditorDialog(checkResult, ServerPathEditorRetryCommand, faqCommand);
            }
        }

        private bool TryApplyDetectedDirectory(string path)
        {
            var detected = AppSettings.TryAutoDetectServerDirectory(path);
            if (detected == null)
                return false;
            var detectedDirs = DefaultValues.GetDefaultDirsList(detected);
            var detectedFiles = DefaultValues.GetDefaultFilesList(detected, path);
            if (AppSettings.CheckServerPath(path, detectedDirs, detectedFiles)?.All(x => x.IsFounded) != true)
                return false;
            pendingServerPath = null;
            AppSettings.ApplyServerLocation(path, detected);
            NotifyServerStateChanged();
            return true;
        }

        private void NotifyServerStateChanged()
        {
            OnPropertyChanged(nameof(ServerPath));
            OnPropertyChanged(nameof(ServerDirectory));
            OnPropertyChanged(nameof(ServerPathValid));
            OnPropertyChanged(nameof(ServerHasAccounts));
            OnPropertyChanged(nameof(HelperModManager));
        }

        private void OpenUrl(string url) => applicationManager.OpenUrl(url);
    }
}