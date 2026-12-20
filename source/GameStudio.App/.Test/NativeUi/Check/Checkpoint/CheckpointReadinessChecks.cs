using System;
using System.IO;
using System.Reflection;

namespace GameStudio.App.NativeUiTests
{
    internal static class CheckpointReadinessChecks
    {
        internal static void Run()
        {
            var method = Assembly.Load("GameStudio.App").GetType("GameStudio.App.BrowserView")!
                .GetMethod("IsCheckpointReady", BindingFlags.Static | BindingFlags.NonPublic)!;

            foreach (var json in new[] { "null", "{\"phase\":\"\"}", "{\"phase\":\"loading\"}", "{\"phase\":\"idle\"}" })
            {
                if ((bool)method.Invoke(null, new object[] { json })!)
                    throw new InvalidOperationException("An incomplete checkpoint cannot be ready.");
            }
            if ((bool)method.Invoke(null, new object[] { "{\"phase\":\"ready\"}" })! == false)
                throw new InvalidOperationException("A confirmed checkpoint must become ready.");
            foreach (var json in new[] { "[]", "{}", "{\"phase\":null}", "{\"phase\":\"unknown\"}" })
                Reject<InvalidDataException>(json);
            Reject<InvalidOperationException>("{\"phase\":\"failed\",\"reason\":\"Required service failed\"}");
            Console.WriteLine("PASS Transient null/loading checkpoint status waits; malformed and failed status still reject; only ready admits playback.");

            void Reject<T>(string json) where T : Exception
            {
                try { method.Invoke(null, new object[] { json }); }
                catch (TargetInvocationException error) when (error.InnerException is T) { return; }
                throw new InvalidOperationException("Expected " + typeof(T).Name);
            }
        }
    }
}
