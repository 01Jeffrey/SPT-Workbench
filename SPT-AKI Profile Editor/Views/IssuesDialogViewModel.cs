using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.Enums;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Threading.Tasks;

namespace SPT_AKI_Profile_Editor.Views
{
    public class IssuesDialogViewModel(RelayCommand saveCommand, IIssuesService issuesService, object context) : ClosableDialogViewModel(context)
    {
        public IIssuesService IssuesService { get; } = issuesService;
        public RelayCommand SaveCommand { get; } = saveCommand;
        public RelayCommand FixCommand => new(async obj => await ExecuteFixCommand(obj));
        public RelayCommand IgnoreCommand => new(obj => ExecuteSaveCommand(IssuesAction.AlwaysIgnore));
        public RelayCommand FixAllCommand => new(obj => ExecuteSaveCommand(IssuesAction.AlwaysFix));
        public bool RemeberAction { get; set; } = false;

        private async Task ExecuteFixCommand(object obj)
        {
            if (obj is Action command)
            {
                command.Invoke();
                IssuesService.GetIssues();
            }
            if (!IssuesService.HasIssues)
            {
                await CloseDialog();
                SaveCommand.Execute(null);
            }
        }

        private async void ExecuteSaveCommand(IssuesAction issuesAction)
        {
            if (issuesAction == IssuesAction.AlwaysFix)
            {
                IssuesService.FixAllIssues();
                if (IssuesService.HasIssues)
                {
                    System.Windows.MessageBox.Show("部分条件无法同时满足，请检查剩余问题。尚未写入存档。", "自动修复已停止");
                    return;
                }
            }
            await CloseDialog();
            if (RemeberAction)
                AppData.AppSettings.IssuesAction = issuesAction;
            SaveCommand.Execute(null);
        }
    }
}
