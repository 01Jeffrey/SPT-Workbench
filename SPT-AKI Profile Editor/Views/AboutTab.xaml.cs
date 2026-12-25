using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace SPT_AKI_Profile_Editor.Views
{
    public partial class AboutTab : UserControl
    {
        public const string RepositoryUrl = "https://github.com/01Jeffrey/SPT-Workbench";

        public AboutTab()
        {
            InitializeComponent();
        }

        private void RepoLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            OpenRepository();
            e.Handled = true;
        }

        private void OpenRepo_Click(object sender, RoutedEventArgs e)
        {
            OpenRepository();
        }

        private async void CopyRepo_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(RepositoryUrl);
                CopyLinkButton.Content = "已复制";
                await Task.Delay(1800);
                CopyLinkButton.Content = "复制链接";
            }
            catch
            {
                CopyLinkButton.Content = "复制失败";
            }
        }

        private static void OpenRepository()
        {
            try
            {
                Process.Start(new ProcessStartInfo(RepositoryUrl) { UseShellExecute = true });
            }
            catch
            {
            }
        }
    }
}
