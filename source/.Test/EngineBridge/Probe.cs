using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

internal sealed class Probe : Application
{
    [STAThread]
    public static int Main(string[] args)
    {
        GameStudio.App.NativeUiTests.FixtureProcessJob.Attach();
        return AppBuilder.Configure<Probe>().UsePlatformDetect().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        Dispatcher.UIThread.Post(async () =>
        {
            var result = 0;

            try { await TestAsync(); }
            catch (Exception error)
            {
                Console.WriteLine(error);
                result = 1;
            }
            ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(result);
        });
    }

    private static async Task TestAsync()
    {
        Benchmark.Memory("initial");
        var clock = Stopwatch.StartNew();
        var bridge = new EngineBridge("bridge.html");

        try
        {
            await bridge.StartAsync();
            Console.WriteLine("Ready ms " + clock.ElapsedMilliseconds);
            await Benchmark.RunAsync(bridge);
        }
        finally
        {
            bridge.Close();
            await Task.Delay(1200);
            Benchmark.Memory("detached");
        }
    }
}
