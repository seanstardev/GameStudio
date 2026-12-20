using System;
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
            => new(root, _policy);

        public static bool ParseAuthoring(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            if (args.Length == 0 || args is ["--new-user"] or ["--workspace-changes"] or ["--workspace-changes-resume"])
                return false;
            if (args.Length == 1 && args[0] == "--authoring")
                return true;

            throw new ArgumentException(
                "Usage: GameStudio.App.exe [--authoring | --new-user | --workspace-changes | --workspace-changes-resume]. No argument uses installed content.", nameof(args));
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

                _content = Create(_test?.Root
                    ?? PortableSession.Resolve(AppContext.BaseDirectory));

                _configured = true;
            }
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
