using System;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ExerciseMarkAnalyzer
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            EncodingCompatibility.RegisterProviderIfAvailable();

            var mutexName = "Local\\ExerciseMarkAnalyzer.SingleInstance";
            bool created;
            using (var mutex = new Mutex(true, mutexName, out created))
            {
                if (!created)
                {
                    MessageBox.Show(
                        "练习批改统计已经在运行。",
                        "练习批改统计",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += OnDispatcherUnhandledException;
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                app.Run(new MainWindow());
            }
        }

        private static void OnDispatcherUnhandledException(
            object sender,
            DispatcherUnhandledExceptionEventArgs e)
        {
            WriteCrashLog(e.Exception);
            MessageBox.Show(
                "程序遇到问题，已保存诊断记录。\n\n" + e.Exception.Message,
                "练习批改统计",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            e.Handled = true;
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            WriteCrashLog(e.ExceptionObject as Exception);
        }

        private static void WriteCrashLog(Exception exception)
        {
            try
            {
                var root = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ExerciseMarkAnalyzer",
                    "Logs");
                System.IO.Directory.CreateDirectory(root);
                var path = System.IO.Path.Combine(
                    root,
                    "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                System.IO.File.WriteAllText(
                    path,
                    exception == null ? "未知错误" : exception.ToString(),
                    Encoding.UTF8);
            }
            catch
            {
                // A crash logger must never hide the original failure.
            }
        }
    }

    internal static class EncodingCompatibility
    {
        public static void RegisterProviderIfAvailable()
        {
            // .NET Framework ships the code pages used by legacy Chinese filenames.
            // This method intentionally remains a no-op and keeps the entry point
            // source-compatible with a future .NET implementation.
        }
    }
}
