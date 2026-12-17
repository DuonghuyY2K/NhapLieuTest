using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace NhapLieuTest
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            StartupLogger.Write("Application startup begin.");
            StartupLogger.Write(
                $"Environment: Machine='{Environment.MachineName}', User='{Environment.UserName}', OS='{Environment.OSVersion}', Framework='{Environment.Version}', BaseDirectory='{AppDomain.CurrentDomain.BaseDirectory}', Executable='{Assembly.GetExecutingAssembly().Location}'.");
            RegisterGlobalExceptionHandlers();

            try
            {
                base.OnStartup(e);
                StartupLogger.Write("Creating MainWindow.");

                var mainWindow = new MainWindow();
                MainWindow = mainWindow;
                mainWindow.Show();

                StartupLogger.Write("MainWindow shown successfully.");
            }
            catch (Exception ex)
            {
                StartupLogger.Write("Startup failed before main window finished showing.", ex);
                MessageBox.Show(
                    $"Ứng dụng khởi động lỗi. Vui lòng gửi file log:\n{StartupLogger.LogPath}\n\n{ex.Message}",
                    "Lỗi khởi động",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                throw;
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            StartupLogger.Write($"Application exit. Code={e.ApplicationExitCode}.");
            base.OnExit(e);
        }

        private static void RegisterGlobalExceptionHandlers()
        {
            Current.DispatcherUnhandledException -= Current_DispatcherUnhandledException;
            Current.DispatcherUnhandledException += Current_DispatcherUnhandledException;

            AppDomain.CurrentDomain.UnhandledException -= CurrentDomain_UnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;

            TaskScheduler.UnobservedTaskException -= TaskScheduler_UnobservedTaskException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        }

        private static void Current_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            StartupLogger.Write("Dispatcher unhandled exception.", e.Exception);
        }

        private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var exception = e.ExceptionObject as Exception;
            StartupLogger.Write($"AppDomain unhandled exception. IsTerminating={e.IsTerminating}.", exception);
        }

        private static void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            StartupLogger.Write("TaskScheduler unobserved task exception.", e.Exception);
        }
    }

    internal static class StartupLogger
    {
        private static readonly object Sync = new();
        private static string? _logPath;

        public static string LogPath => _logPath ??= BuildLogPath();

        public static void Write(string message, Exception? exception = null)
        {
            try
            {
                var logLine = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
                if (exception != null)
                {
                    logLine = $"{logLine}{Environment.NewLine}{exception}{Environment.NewLine}";
                }
                else
                {
                    logLine = $"{logLine}{Environment.NewLine}";
                }

                lock (Sync)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                    File.AppendAllText(LogPath, logLine);
                }
            }
            catch
            {
            }
        }

        private static string BuildLogPath()
        {
            var logDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NhapLieuTest",
                "Logs");

            return Path.Combine(logDirectory, $"startup-{DateTime.Now:yyyyMMdd}.log");
        }
    }
}
