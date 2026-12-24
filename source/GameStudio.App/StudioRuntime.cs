using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Content;

namespace GameStudio.App
{
    // Composition context. Each browser/store captures its folder before asynchronous work begins.
    /// <summary>Resolves the content policy and active folders before workspace services are created.</summary>
    internal static class StudioRuntime
    {
        private static readonly object Gate = new();
        private static bool _configured;
        private static ContentPolicyEnum _policy = ContentPolicyEnum.Installed;
        private static string? _authoredData;
        private static ContentStore? _content;
        private static ContentStore Current
            => Volatile.Read(ref _content)
                ?? throw new InvalidOperationException("Configure Studio before using workspace content.");
        private static TestWorkspace? _test;
        public static bool IsTestWorkspace
            => _test != null;
        public static bool SeedRecoveryTest { get; private set; }

        public static bool IsAuthoring
            => _policy == ContentPolicyEnum.Authoring;

        public static StudioFoldersDto Folders
            => Current.Folders;

        public static ContentStore Create(string root)
            => new(root, _policy, _authoredData);

        public static bool ParseAuthoring(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            if (args.Length == 0 || args is ["--new-user"] or ["--workspace-changes"] or ["--workspace-changes-resume"])
                return false;
            if (args is ["--authoring"] or ["--authoring", _, _])
                return true;

            throw new ArgumentException(
                "Usage: GameStudio.exe [--authoring [root data] | --new-user | --workspace-changes | --workspace-changes-resume]. No argument uses installed content.", nameof(args));
        }

        public static void Configure(string[] args)
        {
            var authoring = ParseAuthoring(args);
            lock (Gate)
            {
                if (_configured)
                    throw new InvalidOperationException(
                        "Content mode is selected once at startup. Restart Studio to change it.");

                _policy = authoring
                    ? ContentPolicyEnum.Authoring
                    : ContentPolicyEnum.Installed;

                if (args is ["--new-user"] or ["--workspace-changes"] or ["--workspace-changes-resume"])
                {
                    _test = new TestWorkspace(args[0] == "--new-user", args[0] == "--workspace-changes-resume");
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => _test.Dispose();
                    SeedRecoveryTest = _test.SeedRecovery;
                }

                if (args is ["--authoring", var root, var data])
                {
                    root = AuthoringRoot(root);
                    data = Path.GetFullPath(data, root);
                    if (Directory.Exists(Path.Combine(root, "Workspace")) == false || Directory.Exists(data) == false)
                        throw new InvalidOperationException("Check the Authoring workspace and live Data paths in the launch profile.");

                    _authoredData = data;
                    _content = Create(root);
                }
                else
                {
                    var selected = _test?.Root
                        ?? PortableSession.Resolve(AppContext.BaseDirectory);

                    // An installed session must never repair or seed an authoring tree.
                    if (authoring == false && ContentStore.IsAuthoringRoot(selected))
                        selected = AppContext.BaseDirectory;

                    // The single-argument profile selects the workspace through the portable session.
                    // A split workspace still needs the same live Data as the explicit launch.
                    if (authoring && File.Exists(Path.Combine(selected, "GameStudioAuthoring.sln")))
                    {
                        _authoredData = Path.GetFullPath(File.ReadAllText(Path.Combine(selected, "authoring-data")).Trim(), selected);
                        if (Directory.Exists(Path.Combine(selected, "Workspace")) == false || Directory.Exists(_authoredData) == false)
                            throw new InvalidOperationException("Check the selected Authoring workspace and its live Data path.");
                    }

                    _content = Create(selected);
                }

                _configured = true;
            }
        }

        // Visual Studio and the CLI can use different working directories for the same profile.
        private static string AuthoringRoot(string root)
        {
            if (Path.IsPathFullyQualified(root))
                return Path.GetFullPath(root);

            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "GameStudio.App.csproj")))
                    return Path.GetFullPath(root, directory.FullName);

                directory = directory.Parent;
            }

            return Path.GetFullPath(root);
        }

        public static async Task SeedRecoveryAsync(string folder, AppSettings settings)
        {
            if (_test == null || SeedRecoveryTest == false || _test.Root != folder)
                throw new InvalidOperationException("Recovery setup requires the isolated test workspace.");

            await RecoveryScenario.SeedAsync(folder, settings).ConfigureAwait(false);
            _test.MarkReady();
            SeedRecoveryTest = false;
        }

        public static Task InitializeAsync()
            => Current.InitializeAsync();

        public static void Use(ContentStore content)
        {
            ArgumentNullException.ThrowIfNull(content);
            Volatile.Write(ref _content, content);
        }

        public static string ReadText(string root, string relative)
            => Create(root).ReadText(relative);
    }
}
