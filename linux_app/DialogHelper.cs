using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace desktop_csharp.LinuxApp
{
    public static class DialogHelper
    {
        public static async Task ShowMessageAsync(Window owner, string title, string message)
        {
            var dlg = new Window
            {
                Title = title,
                Width = 480,
                MinHeight = 190,
                MaxHeight = 520,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };
            if (Application.Current?.Resources.TryGetResource("BgLevel1", null, out var bg) == true && bg is IBrush bgBrush)
                dlg.Background = bgBrush;

            var okBtn = new Button
            {
                Content = "OK",
                Width = 96,
                HorizontalAlignment = HorizontalAlignment.Right,
                Classes = { "AccentBtn" }
            };
            okBtn.Click += (_, _) => dlg.Close();

            var scroll = new ScrollViewer
            {
                MaxHeight = 360,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = Application.Current?.Resources["TextSecondary"] as IBrush ?? Brushes.White
                }
            };

            dlg.Content = new Border
            {
                Padding = new Thickness(20),
                Child = new StackPanel
                {
                    Spacing = 16,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = title,
                            FontSize = 15,
                            FontWeight = FontWeight.Bold,
                            Foreground = Application.Current?.Resources["AccentText"] as IBrush ?? Brushes.Cyan
                        },
                        scroll,
                        okBtn
                    }
                }
            };

            await dlg.ShowDialog(owner);
        }
    }
}
