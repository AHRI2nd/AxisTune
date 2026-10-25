using System;
using System.IO;
using Avalonia;
using Avalonia.Threading;
using AxisTune.App.Services;

namespace AxisTune.App;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        InstanceIdentity identity;
        try { identity = InstanceIdentity.CaptureCurrent(); }
        catch (Exception ex)
        {
            LogCrash("InstanceIdentity", ex);
            return;
        }

        using var registration = new InstanceRegistration(identity);
        bool quitRequest = args.Any(arg => string.Equals(arg, "--quit", StringComparison.OrdinalIgnoreCase));
        if (!registration.IsPrimary)
        {
            InstanceVerb verb = quitRequest ? InstanceVerb.Quit : InstanceVerb.ShowWindow;
            try { _ = InstanceIpc.SendAsync(identity, verb).GetAwaiter().GetResult(); }
            catch { }
            return;
        }
        if (quitRequest) return;

        SetupGlobalExceptionHandlers();
        using var ipcCancellation = new CancellationTokenSource();
        Task ipcTask = InstanceIpc.RunServerAsync(identity, DispatchInstanceRequestAsync, CompleteInstanceQuitAsync, ipcCancellation.Token);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            LogCrash("StartupException", ex);
            throw;
        }
        finally
        {
            ipcCancellation.Cancel();
            try { ipcTask.GetAwaiter().GetResult(); } catch { }
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

    private static Task<bool> DispatchInstanceRequestAsync(InstanceVerb verb)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var app = Application.Current as App;
                completion.TrySetResult(app is not null && await app.HandleInstanceRequestAsync(verb));
            }
            catch { completion.TrySetResult(false); }
        });
        return completion.Task;
    }

    private static Task CompleteInstanceQuitAsync()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(() =>
        {
            try { (Application.Current as App)?.CompleteInstanceQuit(); }
            finally { completion.TrySetResult(); }
        });
        return completion.Task;
    }

    private static void SetupGlobalExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("UnhandledException", e.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxisTune");
            Directory.CreateDirectory(dir);
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}\n{ex}\n\n";
            File.AppendAllText(Path.Combine(dir, "crash.log"), line);
        }
        catch { /* 로깅 실패는 무시 */ }
    }
}
