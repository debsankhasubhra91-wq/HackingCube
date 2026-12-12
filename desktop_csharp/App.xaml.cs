using System;
using System.Linq;
using System.Windows;
using desktop_csharp.Services;

namespace desktop_csharp;

/// <summary>
/// Interaction logic for App.xaml
/// Supports dual mode: Interactive WPF GUI or Headless CI/CD Automation CLI
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Global unhandled exception handlers to prevent crashes on rapid clicks or unexpected UI events
        this.DispatcherUnhandledException += (sender, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"[CRITICAL UI EXCEPTION]: {args.Exception}");
            args.Handled = true; // Prevents the application from crashing
        };

        AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"[CRITICAL DOMAIN EXCEPTION]: {args.ExceptionObject}");
        };

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (sender, args) =>
        {
            System.Diagnostics.Debug.WriteLine($"[CRITICAL TASK EXCEPTION]: {args.Exception}");
            args.SetObserved(); // Suppress task crash
        };

        bool isCliMode = e.Args.Any(arg => 
            arg.Equals("--cli", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--target", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("-t", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
            arg.Equals("-h", StringComparison.OrdinalIgnoreCase));

        if (isCliMode)
        {
            try
            {
                int exitCode = await CliScanRunner.RunAsync(e.Args);
                Environment.ExitCode = exitCode;
                Shutdown(exitCode);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[FATAL] CLI startup error: {ex.Message}");
                Shutdown(2);
            }
        }
        else
        {
            var mainWindow = new MainWindow();
            mainWindow.Show();
        }
    }
}
