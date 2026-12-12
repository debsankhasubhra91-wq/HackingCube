using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace desktop_csharp
{
    public static class CustomMessageBox
    {
        public static void Show(string message, string title = "Information", MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
        {
            var win = new Window
            {
                Title = title,
                Width = 500,
                Height = 350,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResizeWithGrip,
                Topmost = true,
                Background = (Brush)Application.Current.FindResource("BgLevel2") ?? Brushes.Black,
                Foreground = (Brush)Application.Current.FindResource("TextPrimary") ?? Brushes.White,
                WindowStyle = WindowStyle.SingleBorderWindow
            };
            
            var grid = new Grid { Margin = new Thickness(20) };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            
            var text = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                FontSize = 13,
                Margin = new Thickness(0, 0, 10, 0)
            };
            var scrollViewer = new ScrollViewer
            {
                Content = text,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Grid.SetRow(scrollViewer, 0);
            grid.Children.Add(scrollViewer);
            
            var btn = new Button
            {
                Content = "OK",
                Width = 80,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 15, 0, 0),
                Background = (Brush)Application.Current.FindResource("Accent") ?? Brushes.Blue,
                Foreground = Brushes.White,
                Cursor = System.Windows.Input.Cursors.Hand,
                BorderThickness = new Thickness(0)
            };
            btn.Click += (s, e) => win.Close();
            Grid.SetRow(btn, 1);
            grid.Children.Add(btn);
            
            win.Content = grid;
            win.ShowDialog();
        }

        public static MessageBoxResult ShowWithResult(string message, string title, MessageBoxButton button, MessageBoxImage icon)
        {
            if (button == MessageBoxButton.OK)
            {
                Show(message, title, button, icon);
                return MessageBoxResult.OK;
            }

            MessageBoxResult result = MessageBoxResult.No;
            var win = new Window
            {
                Title = title,
                Width = 500,
                Height = 350,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResizeWithGrip,
                Topmost = true,
                Background = (Brush)Application.Current.FindResource("BgLevel2") ?? Brushes.Black,
                Foreground = (Brush)Application.Current.FindResource("TextPrimary") ?? Brushes.White,
                WindowStyle = WindowStyle.SingleBorderWindow
            };
            
            var grid = new Grid { Margin = new Thickness(20) };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            
            var text = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                FontSize = 13,
                Margin = new Thickness(0, 0, 10, 0)
            };
            var scrollViewer = new ScrollViewer
            {
                Content = text,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Grid.SetRow(scrollViewer, 0);
            grid.Children.Add(scrollViewer);
            
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,15,0,0) };
            var btnYes = new Button { Content = "Yes", Width = 80, Height = 30, Margin = new Thickness(0,0,10,0), Background = (Brush)Application.Current.FindResource("Accent") ?? Brushes.Blue, Foreground = Brushes.White, Cursor = System.Windows.Input.Cursors.Hand, BorderThickness = new Thickness(0) };
            var btnNo = new Button { Content = "No", Width = 80, Height = 30, Background = (Brush)Application.Current.FindResource("BgLevel3") ?? Brushes.Gray, Foreground = (Brush)Application.Current.FindResource("TextPrimary") ?? Brushes.White, Cursor = System.Windows.Input.Cursors.Hand, BorderThickness = new Thickness(0) };
            
            btnYes.Click += (s, e) => { result = MessageBoxResult.Yes; win.Close(); };
            btnNo.Click += (s, e) => { result = MessageBoxResult.No; win.Close(); };
            
            sp.Children.Add(btnYes);
            sp.Children.Add(btnNo);
            
            Grid.SetRow(sp, 1);
            grid.Children.Add(sp);
            
            win.Content = grid;
            win.ShowDialog();
            
            return result;
        }
    }
}
