using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SPT_AKI_Profile_Editor.Views
{
    internal static class RewardTabEvents
    {
        public static void Bind(UserControl tab, Action refresh, Action clear, Action refreshMail = null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, tab.Dispatcher);
            var profile = AppData.Profile;
            Character current = null;

            void ScheduleExpiry()
            {
                timer.Stop();
                if (refreshMail == null || profile.NextMailExpiry() is not TimeSpan delay) return;
                timer.Interval = delay;
                timer.Start();
            }

            void Reload()
            {
                if (!tab.IsLoaded) return;
                current = profile.Characters?.Pmc;
                refresh();
                ScheduleExpiry();
            }

            void ProfileChanged(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(Profile.LoadedText))
                    tab.Dispatcher.InvokeAsync(Reload);
            }

            // Refresh availability without resetting filters, pending level selections or ending checkboxes.
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!tab.IsLoaded || current != profile.Characters?.Pmc) return;
                refreshMail();
                ScheduleExpiry();
            };
            tab.Loaded += (_, _) =>
            {
                profile.PropertyChanged += ProfileChanged;
                Reload();
            };
            tab.Unloaded += (_, _) =>
            {
                timer.Stop();
                profile.PropertyChanged -= ProfileChanged;
                current = null;
                clear();
            };
        }
    }
}
