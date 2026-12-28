using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using SPT_AKI_Profile_Editor.Core.ProgressTransfer;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.IO;
using System.Threading.Tasks;

namespace SPT_AKI_Profile_Editor.Views
{
    public class ProgressTransferTabViewModel(IWindowsDialogs windowsDialogs, IWorker worker,
        IDialogManager dialogManager) : BindableViewModel
    {
        public SettingsModel SettingsModel { get; } = new();

        public RelayCommand SelectAll => new(_ => SettingsModel.ChangeAll(true));

        public RelayCommand DeselectAll => new(_ => SettingsModel.ChangeAll(false));

        public RelayCommand ExportProgress => new(_ => ExportProgressTask());

        public RelayCommand ImportProgress => new(async _ => await ImportProgressTask());

        private void ExportProgressTask()
        {
            var (success, path) = windowsDialogs.SaveProfileProgressDialog(Profile.Characters.Pmc.Info.Nickname);
            if (success)
                worker.AddTask(ProgressTask(() => ProgressTransferService.ExportProgress(SettingsModel, Profile, path),
                    "tab_presets_export"));
        }

        private async Task ImportProgressTask()
        {
            var (success, path, _) = windowsDialogs.OpenBuildDialog(false);
            if (!success) return;
            if (!SettingsModel.Clothing || !SettingsModel.ReplaceClothing)
            {
                worker.AddTask(ProgressTask(() => ProgressTransferService.ImportProgress(SettingsModel, Profile, path), "tab_presets_import"));
                return;
            }

            try
            {
                var imported = ProgressTransferService.ReadProgress(path);
                var character = Profile.Characters.Pmc;
                if (!await ConfirmClothingOverwrite(imported) || character != Profile.Characters.Pmc) return;
                worker.AddTask(ProgressTask(() => ProgressTransferService.ImportProgress(SettingsModel, Profile, imported),
                    "tab_presets_import"));
            }
            catch (Exception ex) { await dialogManager.ShowOkMessageAsync("导入失败", ex.Message); }
        }

        internal Task<bool> ConfirmClothingOverwrite(ProfileProgress imported)
        {
            if (imported.Clothing == null) return Task.FromResult(true);
            var plan = ProgressTransferService.PlanClothing(Profile, imported, replace: true);
            if (plan.RemovedIds.Length == 0) return Task.FromResult(true);

            string details;
            try
            {
                var catalog = new ArenaClothingCatalog(ServerInstallation.Current(), ServerDatabase);
                details = $"其中包含 {catalog.CountExtraClothing(plan.RemovedIds)} 件 Arena 扩展服装。";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Newtonsoft.Json.JsonException)
            {
                details = "无法读取扩展服装清单，可能包含 Arena 扩展服装。";
            }
            return dialogManager.YesNoDialog("覆盖服装",
                $"将移除 {plan.RemovedIds.Length} 条现有服装授权。{details}是否继续导入？");
        }
    }
}
