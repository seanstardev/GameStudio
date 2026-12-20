using System;
using System.Linq;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class EngineDiagnosticTests
    {
        internal static void Run()
        {
            var diagnostics = new OperationDiagnostics();

            using (var operation = diagnostics.Begin("diagnostic-test"))
            {
                for (var index = 0; index < 22; index++)
                {
                    using var stage = operation.StartStage("row-" + index);
                }
            }

            var observations = diagnostics.Drain().ToArray();

            for (var count = 0; count <= 42; count++)
            {
                var input = observations.Take(count).ToArray();
                var before = input.ToArray();
                var expected = input.Where((row, index) => index < 2 || index >= input.Length - 12).ToArray();
                var retained = NativeProjectEngine.RetainDiagnosticRows(input);

                if (retained.SequenceEqual(expected) == false || input.SequenceEqual(before) == false)
                    throw new InvalidOperationException(
                        "Diagnostic retention changed ordering, contents or input at count " + count);
            }

            NativeProjectFixture.Rejects<ArgumentNullException>(
                () => NativeProjectEngine.RetainDiagnosticRows(null!),
                "Diagnostic retention rejects missing input");
            Console.WriteLine("PASS Diagnostic batches of 0-42 observations retain exact bounded ordering, including a single row.");
        }
    }
}
