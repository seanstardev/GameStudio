using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

namespace GameStudio.App
{
    /// <summary>Selects the launch policy, prepares Studio content and keeps error logging alive through shutdown.</summary>
    internal static class Program
    {
        private static AppLog? _errorLog;
        public static AppLog ErrorLog
        {
            get
                => Volatile.Read(ref _errorLog)
                    ?? InitializeLog();
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                Volatile.Write(ref _errorLog, value);
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            StudioRuntime.Configure(args);
            // Validate/repair content before creating workspace-bound UI or logging owners.
            StudioRuntime.InitializeAsync().GetAwaiter().GetResult();
            ErrorLog = new AppLog(StudioRuntime.Folders.Workspace);

            void BackgroundFailure(object? sender, UnhandledExceptionEventArgs failure)
            {
                if (failure.ExceptionObject is Exception error)
                    ErrorLog.TryWriteError("unhandled-runtime", error, context: "Terminating: " + failure.IsTerminating);
            }

            void UnobservedFailure(object? sender, UnobservedTaskExceptionEventArgs failure)
            {
                _ = ErrorLog.RecordErrorAsync("unobserved-task", failure.Exception);
                // Keep the runtime's existing exception policy; recording is not recovery.
            }

            AppDomain.CurrentDomain.UnhandledException += BackgroundFailure;
            TaskScheduler.UnobservedTaskException += UnobservedFailure;

            try
            {
                AppBuilder.Configure<StudioApp>().UsePlatformDetect()
                    .StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
            }
            catch (Exception error)
            {
                // Fatal UI/startup failures need a synchronous final write before propagation.
                ErrorLog.TryWriteError("unhandled-ui-or-startup", error);

                throw;
            }
            finally
            {
                AppDomain.CurrentDomain.UnhandledException -= BackgroundFailure;
                TaskScheduler.UnobservedTaskException -= UnobservedFailure;
                ErrorLog.ErrorCompletion.GetAwaiter().GetResult();
            }
        }

        private static AppLog InitializeLog()
        {
            var log = new AppLog(StudioRuntime.Folders.Workspace);

            return Interlocked.CompareExchange(ref _errorLog, log, null)
                ?? log;
        }
    }
}
