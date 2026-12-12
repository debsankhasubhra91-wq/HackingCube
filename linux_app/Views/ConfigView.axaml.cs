using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using desktop_csharp.Core;

namespace desktop_csharp.LinuxApp.Views
{
    public partial class ConfigView : UserControl
    {
        public ConfigView()
        {
            InitializeComponent();
            MaxThreadsBox.Text = GlobalConfig.MaxConcurrentRequests.ToString();
            DelayBox.Text = GlobalConfig.RequestDelayMs.ToString();
            GlobalHeadersBox.Text = GlobalConfig.GlobalHeaders;
            GlobalCookiesBox.Text = GlobalConfig.GlobalCookies;
            TxtWordlistPath.Text = GlobalConfig.CustomWordlistPath ?? string.Empty;
        }

        private async void BtnBrowseWordlist_Click(object? sender, RoutedEventArgs e)
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Custom Wordlist",
                AllowMultiple = false
            });
            if (files.Count > 0)
                TxtWordlistPath.Text = files[0].Path.LocalPath;
        }

        private void BtnClearWordlist_Click(object? sender, RoutedEventArgs e)
        {
            TxtWordlistPath.Text = string.Empty;
        }

        private async void BtnSave_Click(object? sender, RoutedEventArgs e)
        {
            var topLevel = TopLevel.GetTopLevel(this) as Window;
            if (!int.TryParse(MaxThreadsBox.Text?.Trim(), out int threads) || threads < 1 || threads > 200)
            {
                if (topLevel != null) await DialogHelper.ShowMessageAsync(topLevel, "Invalid Input", "Max Concurrent Requests must be between 1 and 200.");
                return;
            }
            if (!int.TryParse(DelayBox.Text?.Trim(), out int delay) || delay < 0)
            {
                if (topLevel != null) await DialogHelper.ShowMessageAsync(topLevel, "Invalid Input", "Request Delay must be 0 or greater.");
                return;
            }

            GlobalConfig.MaxConcurrentRequests = threads;
            GlobalConfig.RequestDelayMs = delay;
            GlobalConfig.GlobalHeaders = GlobalHeadersBox.Text ?? string.Empty;
            GlobalConfig.GlobalCookies = GlobalCookiesBox.Text ?? string.Empty;
            GlobalConfig.CustomWordlistPath = string.IsNullOrWhiteSpace(TxtWordlistPath.Text) ? null : TxtWordlistPath.Text.Trim();

            if (topLevel != null)
                await DialogHelper.ShowMessageAsync(topLevel, "Configuration Saved", "Global scan settings updated.");
        }

        public ScanConfiguration GetConfig()
        {
            return new ScanConfiguration
            {
                MaxConcurrentRequests = int.TryParse(MaxThreadsBox.Text?.Trim(), out int t) && t > 0 ? t : 25,
                RequestDelayMs = int.TryParse(DelayBox.Text?.Trim(), out int d) && d >= 0 ? d : 0,
                CustomWordlistPath = TxtWordlistPath.Text?.Trim() ?? string.Empty
            };
        }
    }
}
