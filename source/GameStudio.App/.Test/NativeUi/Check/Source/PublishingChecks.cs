using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace GameStudio.App.NativeUiTests
{
    internal static class PublishingChecks
    {
        public static void Run()
        {
            var window = new Window { Width = 400, Height = 200, ShowActivated = false, Position = new PixelPoint(-3000, 30) };
            var remembered = Path.Combine(AppContext.BaseDirectory, "publish-dialog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(remembered);
            window.Show();

            try
            {
                var provider = RecordingProvider.Create(window.StorageProvider);

                var show = Assembly.Load("GameStudio.App").GetType("GameStudio.App.GamePublishDialog")!.GetMethod("ShowAsync")
                    ?? throw new InvalidOperationException(
                        "Publish dialog entry point is unavailable.");

                Invoke(null);
                if (provider.DesktopRequests != 1 || provider.Start == null || provider.Name != "Fixture Game.html"
                    || provider.Extension != "html" || provider.Overwrite != true || provider.HtmlFilter == false)
                    throw new InvalidOperationException(
                        "The first publish did not request Desktop and HTML Save options.");

                Invoke(remembered);
                if (provider.DesktopRequests != 1 || string.Equals(
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(provider.Start!.LocalPath)),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(remembered)), StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "The remembered game folder was not passed to the system picker.");

                Invoke(Path.Combine(remembered, "missing"));
                if (provider.DesktopRequests != 2 || provider.Calls != 3)
                    throw new InvalidOperationException(
                        "A missing export folder did not fall back to Desktop.");

                Console.WriteLine("PASS Actual Avalonia storage folders feed Desktop/remembered/missing-folder fallback, HTML filename/filter and overwrite options; cancel returns no file.");

                if (Environment.GetEnvironmentVariable("GAMESTUDIO_PUBLISH_GAME") is string gamePath)
                {
                    var folder = Path.Combine(AppContext.BaseDirectory, "publish-" + Guid.NewGuid().ToString("N"));
                    FixtureFolders.Use(folder);
                    var service = Assembly.Load("GameStudio.App").GetType("GameStudio.App.EngineBridgeService")!;
                    service.GetMethod("Start")!.Invoke(null, null);

                    try
                    {
                        var bytes = File.ReadAllBytes(gamePath);
                        var source = Program.Create("ProjectSourceDto", bytes);
                        var destination = Path.Combine(AppContext.BaseDirectory, "Published-Game.html");
                        var publisher = Assembly.Load("GameStudio.App").GetType("GameStudio.App.GamePublisher")!;
                        var write = Task.Run(() => publisher.GetMethod("Write")!.Invoke(null, new object[] { Environment.CurrentDirectory, source, destination }));
                        Program.Pump(write, 60);
                        var expected = Task.Run(() => Engine.ContainerCodec.Publish(bytes));
                        Program.Pump(expected, 60);
                        if (File.ReadAllBytes(destination).SequenceEqual(expected.Result) == false)
                            throw new InvalidOperationException(
                                "Published file differs from the shared publisher.");
                    }
                    finally
                    {
                        service.GetMethod("Stop")!.Invoke(null, null);
                        FixtureFolders.Delete(folder);
                    }

                    Console.WriteLine("PASS Actual publisher exported an exact real-game snapshot for standalone browser verification.");
                }


                void Invoke(string? folder)
                {
                    var task = (Task<IStorageFile?>)show.Invoke(null, new object?[] { provider.Provider, "Fixture Game", folder })!;
                    Program.Pump(task);
                    if (task.Result != null)
                        throw new InvalidOperationException(
                            "The canceled picker unexpectedly produced a file.");
                }
            }
            finally
            {
                window.Close();
                Directory.Delete(remembered);
            }
        }

        // Current Avalonia prevents hand-written IStorageProvider implementations.
        // DispatchProxy records the public picker contract and forwards real folder lookups.
        public class RecordingProvider : DispatchProxy
        {
            private IStorageProvider? _inner;
            public int DesktopRequests { get; private set; }
            public int Calls { get; private set; }
            public Uri? Start { get; private set; }
            public string? Name { get; private set; }
            public string? Extension { get; private set; }
            public bool? Overwrite { get; private set; }
            public bool HtmlFilter { get; private set; }
            public IStorageProvider Provider
                => (IStorageProvider)(object)this;

            public static RecordingProvider Create(IStorageProvider inner)
            {
                ArgumentNullException.ThrowIfNull(inner);
                var proxy = DispatchProxy.Create<IStorageProvider, RecordingProvider>();
                var recorder = (RecordingProvider)(object)proxy;
                recorder._inner = inner;

                return recorder;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                ArgumentNullException.ThrowIfNull(targetMethod);

                var inner = _inner
                    ?? throw new InvalidOperationException(
                        "The storage recorder has not been initialized.");

                if (targetMethod.Name == nameof(IStorageProvider.SaveFilePickerAsync))
                {
                    var options = (FilePickerSaveOptions)args![0]!;
                    Calls++;
                    Start = options.SuggestedStartLocation?.Path;
                    Name = options.SuggestedFileName;
                    Extension = options.DefaultExtension;
                    Overwrite = options.ShowOverwritePrompt;
                    HtmlFilter = options.FileTypeChoices?.Any(item => item.Patterns?.Contains("*.html") == true) == true;

                    return Task.FromResult<IStorageFile?>(null);
                }
                if (targetMethod.Name == nameof(IStorageProvider.SaveFilePickerWithResultAsync))
                    throw new NotSupportedException(
                        "This fixture records the simple Save dialog only.");
                if (targetMethod.Name == nameof(IStorageProvider.TryGetWellKnownFolderAsync) && args?[0] is WellKnownFolder.Desktop)
                    DesktopRequests++;

                return targetMethod.Invoke(inner, args);
            }
        }
    }
}
