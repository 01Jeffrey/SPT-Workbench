using MahApps.Metro.Controls;
using SPT_AKI_Profile_Editor.Core;
using SPT_AKI_Profile_Editor.Helpers;
using System;
using System.Threading.Tasks;

namespace SPT_AKI_Profile_Editor
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : MetroWindow
    {
        private readonly MainWindowViewModel mainWindowViewModel;
        private bool _shutdown;

        public MainWindow()
        {
            AppDomain.CurrentDomain.UnhandledException += CurrentDomainOnUnhandledException;
            InitializeComponent();
            if (System.Windows.SystemParameters.WorkArea.Width < Width || System.Windows.SystemParameters.WorkArea.Height < Height)
                WindowState = System.Windows.WindowState.Maximized;
            mainWindowViewModel = new MainWindowViewModel(App.ApplicationManager,
                                                          App.WindowsDialogs,
                                                          AppData.HelperModManager,
                                                          new MigrationHelper(),
                                                          null,
                                                          null,
                                                          new CleaningService())
            {
                ConfirmTemplateChanges = Tuner.ConfirmDiscard
            };
            DataContext = mainWindowViewModel;
            this.AllowDragging();
        }

        internal void OpenTemplate(string templateId)
        {
            Tuner.SelectTemplate(templateId);
            TunerPage.IsSelected = true;
            Activate();
        }

        private void CurrentDomainOnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var exception = e.ExceptionObject as Exception;
            App.HandleException(exception ?? new Exception("Unknown Exception!"));
        }

        private void MetroWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (Tuner.IsWriting || (!_shutdown && !Tuner.ConfirmDiscard()))
            {
                e.Cancel = true;
                return;
            }
            if (!e.Cancel && AppData.Profile.IsProfileChanged() && _shutdown == false)
            {
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(async () => await ConfirmShutdown()));
                return;
            }

            App.ApplicationManager.CloseItemViewWindows();
        }

        private async Task ConfirmShutdown()
        {
            _shutdown = await mainWindowViewModel.ConfirmShutdown();
            if (_shutdown)
                System.Windows.Application.Current.Shutdown();
        }
    }
}
