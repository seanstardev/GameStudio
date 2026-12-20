using System;
using System.IO;
using System.Reflection;
using GameStudio.Content;

namespace GameStudio.App.NativeUiTests
{
    internal static class StartupPolicyChecks
    {
        public static void Run()
        {
            var runtime = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioRuntime")!;
            var parse = runtime.GetMethod("ParseAuthoring")!;
            Check(parse.Invoke(null, new object[] { Array.Empty<string>() }) is false, "No arguments select installed mode");
            Check(parse.Invoke(null, new object[] { new[] { "--authoring" } }) is true, "The explicit authoring argument selects authoring mode");
            Reject(() => parse.Invoke(null, new object[] { new[] { "--authoring", "--authoring" } }), typeof(ArgumentException));
            Reject(() => parse.Invoke(null, new object[] { new[] { "--authoring=true" } }), typeof(ArgumentException));
            Reject(() => parse.Invoke(null, new object[] { new[] { "--unknown" } }), typeof(ArgumentException));
            Reject(() => parse.Invoke(null, new object[] { null! }), typeof(ArgumentNullException));
            Reject(() => runtime.GetMethod("Configure")!.Invoke(null, new object[] { Array.Empty<string>() }), typeof(InvalidOperationException));
            Check(runtime.GetProperty("IsAuthoring")!.GetValue(null) is true, "A second configuration cannot change the active authoring policy");

            var area = Path.Combine(AppContext.BaseDirectory, "startup-policy-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Prepare(area);
            File.WriteAllText(Path.Combine(area, "GameStudio.Content.csproj"), "authoring marker");
            var prompt = Path.Combine(area, "Data", "Agent", "Prompt", "project-prompt.txt");
            File.AppendAllText(prompt, "\nAuthoring live-edit witness.");
            var before = File.ReadAllBytes(prompt);

            try
            {
                var store = (ContentStore)runtime.GetMethod("Create")!.Invoke(null, new object[] { area })!;
                store.InitializeAsync().GetAwaiter().GetResult();
                Check(store.ReadText("Agent/Prompt/project-prompt.txt").EndsWith("Authoring live-edit witness.", StringComparison.Ordinal),
                    "The selected policy reads current authored content without restoring embedded bytes");

                try
                {
                    new ContentStore(area, ContentPolicyEnum.Installed).InitializeAsync().GetAwaiter().GetResult();
                    throw new InvalidOperationException("Installed content unexpectedly accepted an authoring root.");
                }
                catch (IOException)
                {
                    Check(Convert.ToHexString(before) == Convert.ToHexString(File.ReadAllBytes(prompt)),
                        "Installed mode refuses an authoring source tree without changing source bytes");
                }
                Reject(() => store.ReadText("../outside"), typeof(ArgumentException));
            }
            finally
            {
                FixtureFolders.Delete(area);
            }
        }

        private static void Reject(Action action, Type expected)
        {
            try
            {
                action();
            }
            catch (Exception error) when ((error is TargetInvocationException
                ? error.InnerException
                : error)?.GetType() == expected)
            {
                Console.WriteLine("PASS Rejected invalid startup operation: " + expected.Name);

                return;
            }

            throw new InvalidOperationException("Expected " + expected.Name);
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
