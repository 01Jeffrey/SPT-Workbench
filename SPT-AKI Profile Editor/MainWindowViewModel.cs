using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Core.HelperClasses;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using SPT_AKI_Profile_Editor.Helpers;
using SPT_AKI_Profile_Editor.Classes;
using System.IO;
using System.Threading.Tasks;

namespace SPT_AKI_Profile_Editor
{
    public class MainWindowViewModel : BindableViewModel
    {
        private readonly IDialogManager _dialogManager;
        private readonly IWindowsDialogs _windowsDialogs;
        private readonly IWorker _worker;
        private readonly IApplicationManager _applicationManager;
        private readonly ICleaningService _cleaningService;
        private readonly IHelperModManager _helperModManager;
        private readonly IMigrationHelper _migrationHelper;

        public MainWindowViewModel(IApplicationManager applicationManager,
                                   IWindowsDialogs windowsDialogs,
                                   IHelperModManager helperModManager,
                                   IMigrationHelper migrationHelper,
                                   IDialogManager dialogManager = null,
                                   IWorker worker = null,
                                   ICleaningService cleaningService = null)
        {
            _dialogManager = dialogManager ?? new MetroDialogManager(this, App.DialogCoordinator);
            _helperModManager = helperModManager;
            _windowsDialogs = windowsDialogs;
            _applicationManager = applicationManager;
            _worker = worker ?? new Worker(_dialogManager);
            _cleaningService = cleaningService;
            ViewModels = new(_dialogManager,
                             _worker,
                             _applicationManager,
                             _windowsDialogs,
                             SaveButtonCommand,
                             ReloadCommand,
                             OpenFAQ,
                             _cleaningService,
                             _helperModManager);
            _migrationHelper = migrationHelper;
        }

        public static RelayCommand OpenFastModeCommand => new(obj => ChangeMode());

        public string WindowTitle => _applicationManager.GetAppTitleWithVersion();

        public RelayCommand OpenFAQ => new(obj => OpenFAQUrl());

        public ViewModelsFactory ViewModels { get; }

        public RelayCommand SaveButtonCommand => new(obj => SaveProfileAndReload());

        internal System.Func<bool> ConfirmTemplateChanges { get; init; }

        public RelayCommand OpenSettingsCommand
            => new(async obj =>
            {
                if (ConfirmTemplateChanges?.Invoke() == false)
                    return;
                if (Profile.IsProfileChanged() &&
                    !await _dialogManager.YesNoDialog("reload_profile_dialog_title", "reload_profile_dialog_caption"))
                    return;
                await _dialogManager.ShowSettingsDialog(ReloadCommand, OpenFAQ, _worker, _helperModManager);
            });

        public RelayCommand InitializeViewModelCommand => new(async obj => await InitializeViewModel());

        public RelayCommand ReloadButtonCommand => new(async obj => await Reload());

        private RelayCommand ReloadCommand => new(obj => StartupEventsWorker());

        public async void SaveProfileAndReload()
        {
            if (AppData.AppSettings.IssuesAction != IssuesAction.AlwaysIgnore)
            {
                AppData.IssuesService.GetIssues();
                if (AppData.IssuesService.HasIssues)
                {
                    switch (AppData.AppSettings.IssuesAction)
                    {
                        case IssuesAction.AlwaysShow:
                            RelayCommand saveCommand = new(obj => SaveAction());
                            await _dialogManager.ShowIssuesDialog(saveCommand, AppData.IssuesService);
                            return;

                        case IssuesAction.AlwaysFix:
                            AppData.IssuesService.FixAllIssues();
                            if (AppData.IssuesService.HasIssues)
                            {
                                await _dialogManager.ShowIssuesDialog(new RelayCommand(_ => SaveAction()), AppData.IssuesService);
                                return;
                            }
                            break;
                    }
                }
            }
            SaveAction();
        }

        public async void StartupEventsWorker()
        {
            if (AppData.AppSettings.PathIsServerFolder() && _applicationManager.CheckProcess())
            {
                await _dialogManager.ShutdownCozServerRunned();
                return;
            }
            _applicationManager.CloseItemViewWindows();
            _worker.AddTask(ProgressTask(() => AppData.StartupEvents(_cleaningService),
                                         AppLocalization.GetLocalizedString("progress_dialog_caption")));
        }

        public async Task<bool> ConfirmShutdown() => await _dialogManager.YesNoDialog(AppLocalization.GetLocalizedString("app_quit"),
                                                                                      AppLocalization.GetLocalizedString("reload_profile_dialog_caption"));

        private static void ChangeMode() => AppData.AppSettings.FastModeOpened = !AppData.AppSettings.FastModeOpened;

        private static bool NeedShowSettings()
            => string.IsNullOrEmpty(AppData.AppSettings.ServerPath)
            || !AppData.AppSettings.PathIsServerFolder()
            || !AppData.AppSettings.ServerHaveProfiles()
            || string.IsNullOrEmpty(AppData.AppSettings.DefaultProfile);

        private WorkerNotification SaveProfileAction()
        {
            ServerInstallation.EnsureStopped(ServerInstallation.Current());
            var path = Path.Combine(AppData.AppSettings.ServerPath, AppData.AppSettings.DirsList[SPTServerDir.profiles],
                                    AppData.AppSettings.DefaultProfile);
            Profile.EnsureUnchanged(path, File.ReadAllText(path));
            AppData.BackupService.CreateBackup(path);
            var results = Profile.Save(path);
            if (results.Count > 0)
                return new WorkerNotification
                {
                    NotificationTitle = AppLocalization.GetLocalizedString("profile_not_saved_dialog_caption"),
                    NotificationDescription = results.GetLocalizedDescription()
                };
            AppData.ReloadProfile(_cleaningService);
            return new WorkerNotification
            {
                NotificationTitle = AppLocalization.GetLocalizedString("save_profile_dialog_title"),
                NotificationDescription = AppLocalization.GetLocalizedString("save_profile_dialog_caption")
            };
        }

        private void OpenFAQUrl() => _applicationManager.OpenUrl(LinksHelper.FAQ);

        private void SaveAction()
        {
            _applicationManager.CloseItemViewWindows();
            var task = new WorkerTask
            {
                Title = AppLocalization.GetLocalizedString("progress_dialog_title"),
                Description = AppLocalization.GetLocalizedString("save_profile_dialog_title")
            };
            task.Action = () => task.WorkerNotification = SaveProfileAction();
            _worker.AddTask(task);
        }

        private async Task InitializeViewModel()
        {
            _applicationManager.ChangeTheme();
            await PerformMigrationIfNeeded();
            if (NeedShowSettings())
                await _dialogManager.ShowSettingsDialog(ReloadCommand,
                                                        OpenFAQ,
                                                        _worker,
                                                        _helperModManager);
            else
                StartupEventsWorker();
        }

        private async Task PerformMigrationIfNeeded()
        {
            var migrationIntent = _migrationHelper.GetMigrationIntent(AppData.AppSettings, AppLocalization);
            if (migrationIntent == null || AppData.AppSettings.SkipMigrationTags.Contains(migrationIntent.Tag))
                return;
            var result = await _dialogManager.YesNoDontAskAgainDialog(migrationIntent.Title,
                                                                      AppLocalization.GetLocalizedString("button_yes"),
                                                                      AppLocalization.GetLocalizedString("button_no"),
                                                                      migrationIntent.Message,
                                                                      false);
            if (result.DontAskAgain)
                AppData.AppSettings.SkipMigrationTag(migrationIntent.Tag);
            if (result.Affirmative)
                _migrationHelper.PerformMigration(AppData.AppSettings, _applicationManager);
        }

        private async Task Reload()
        {
            if (await _dialogManager.YesNoDialog("reload_profile_dialog_title", "reload_profile_dialog_caption"))
                StartupEventsWorker();
        }
    }
}
