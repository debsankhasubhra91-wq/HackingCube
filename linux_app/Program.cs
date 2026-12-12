using System;
using System.Linq;
using Avalonia;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxApp
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool isCliMode = args.Any(arg =>
                arg.Equals("--cli", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--target", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-t", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-h", StringComparison.OrdinalIgnoreCase));

            if (isCliMode)
            {
                try
                {
                    return CliScanRunner.RunAsync(args).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FATAL] CLI error: {ex.Message}");
                    return 2;
                }
            }

            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
    }
}
