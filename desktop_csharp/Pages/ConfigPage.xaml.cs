using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using desktop_csharp.Core;

namespace desktop_csharp.Pages
{
    public partial class ConfigPage : Page
    {
        private bool _initialized;

        public ConfigPage()
        {
            InitializeComponent();
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (_initialized) return;
            _initialized = true;

            MaxThreadsBox.Text = GlobalConfig.MaxConcurrentRequests.ToString();
            DelayBox.Text = GlobalConfig.RequestDelayMs.ToString();
            GlobalHeadersBox.Text = GlobalConfig.GlobalHeaders;
            GlobalCookiesBox.Text = GlobalConfig.GlobalCookies;
            if (TxtWordlistPath != null)
                TxtWordlistPath.Text = GlobalConfig.CustomWordlistPath ?? string.Empty;
        }

        private void BtnBrowseWordlist_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Custom Wordlist File",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() == true)
            {
                TxtWordlistPath.Text = dlg.FileName;
            }
        }

        private void BtnClearWordlist_Click(object sender, RoutedEventArgs e)
        {
            TxtWordlistPath.Text = string.Empty;
        }

        private void SaveBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(MaxThreadsBox.Text.Trim(), out int threads) || threads < 1 || threads > 200)
            {
                CustomMessageBox.Show("Max Concurrent Requests must be a whole number between 1 and 200.", "Invalid Input", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!int.TryParse(DelayBox.Text.Trim(), out int delay) || delay < 0)
            {
                CustomMessageBox.Show("Request Delay (ms) must be 0 or greater.", "Invalid Input", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            GlobalConfig.MaxConcurrentRequests = threads;
            GlobalConfig.RequestDelayMs = delay;
            GlobalConfig.GlobalHeaders = GlobalHeadersBox.Text;
            GlobalConfig.GlobalCookies = GlobalCookiesBox.Text;
            GlobalConfig.CustomWordlistPath = string.IsNullOrWhiteSpace(TxtWordlistPath?.Text) ? null : TxtWordlistPath.Text.Trim();
            
            CustomMessageBox.Show("Configuration saved successfully.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public ScanConfiguration BuildConfig()
        {
            var config = new ScanConfiguration
            {
                MaxConcurrentRequests = int.TryParse(MaxThreadsBox?.Text, out int threads) && threads > 0 ? threads : 25,
                RequestDelayMs = int.TryParse(DelayBox?.Text, out int delay) && delay >= 0 ? delay : 0,
                CustomWordlistPath = TxtWordlistPath?.Text?.Trim() ?? string.Empty
            };
            return config;
        }

        public ScanConfiguration GetConfig() => BuildConfig();

        public void ApplySettings(ScanConfiguration config)
        {
            if (config == null) return;
            if (TxtWordlistPath != null)
                TxtWordlistPath.Text = config.CustomWordlistPath ?? string.Empty;
        }
    }
}
