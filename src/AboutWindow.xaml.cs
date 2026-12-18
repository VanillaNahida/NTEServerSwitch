using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using NTEServerSwitch.Core;

namespace NTEServerSwitch
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
            // 版本号只认程序集（InformationalVersion），编译时 -p:Version=1.2.1-BETA 传什么就显示什么
            VersionText.Text = "版本：" + UpdateChecker.CurrentVersionFullText;
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = e.Uri.AbsoluteUri,
                UseShellExecute = true
            });
            e.Handled = true;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
