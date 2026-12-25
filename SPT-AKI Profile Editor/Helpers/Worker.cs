using SPT_AKI_Profile_Editor.Classes;
using SPT_AKI_Profile_Editor.Core;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SPT_AKI_Profile_Editor.Helpers
{
    public interface IWorker
    {
        public void AddTask(WorkerTask task);
    }

    public class Worker(IDialogManager dialogManager) : IWorker
    {
        private readonly List<WorkerTask> tasks = [];
        private readonly List<WorkerNotification> workerNotifications = [];
        private bool isBusy = false;

        public void AddTask(WorkerTask task)
        {
            tasks.Add(task);
            if (!isBusy)
                RunWorkerAsync();
        }

        private async void RunWorkerAsync()
        {
            isBusy = true;
            try
            {
                do
                {
                    while (tasks.Count > 0)
                    {
                        var task = tasks[0];
                        tasks.RemoveAt(0);
                        await RunTask(task);
                    }
                    await dialogManager.HideProgressDialog();
                    while (workerNotifications.Count > 0)
                    {
                        var notification = workerNotifications[0];
                        workerNotifications.RemoveAt(0);
                        await dialogManager.ShowOkMessageAsync(notification.NotificationTitle, notification.NotificationDescription);
                    }
                } while (tasks.Count > 0);
            }
            finally { isBusy = false; }
        }

        private async Task RunTask(WorkerTask task)
        {
            await dialogManager.ShowProgressDialog(task.Title, task.Description);
            try
            {
                await Task.Run(() => task.Action());
                if (task.WorkerNotification != null)
                    workerNotifications.Add(task.WorkerNotification);
            }
            catch (Exception ex)
            {
                await dialogManager.HideProgressDialog();
                await dialogManager.ShowOkMessageAsync(AppData.AppLocalization.GetLocalizedString("invalid_server_location_caption"),
                                                       ex.Message);
                Logger.Log($"Run Worker Error | {ex.Message}");
            }
        }
    }
}