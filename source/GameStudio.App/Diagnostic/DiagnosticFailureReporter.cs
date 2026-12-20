using System;
using System.Diagnostics;
using System.Threading;

namespace GameStudio.App
{
    // Logging must not recurse into itself or replace the operation being observed.
    /// <summary>Reports failures in diagnostic work without recursively reporting the same error.</summary>
    internal static class DiagnosticFailureReporter
    {
        private static int _reporting;
        private static long _failures;
        private static long _fallbackFailures;
        private static string _lastOrigin = "";
        private static string _lastExceptionType = "";

        internal static long Failures
            => Interlocked.Read(ref _failures);

        internal static long FallbackFailures
            => Interlocked.Read(ref _fallbackFailures);

        internal static string LastOrigin
            => Volatile.Read(ref _lastOrigin);

        internal static string LastExceptionType
            => Volatile.Read(ref _lastExceptionType);

        internal static void Report(string origin, Exception error)
        {
            Interlocked.Increment(ref _failures);

            if (Interlocked.CompareExchange(ref _reporting, 1, 0) != 0)
            {
                Interlocked.Increment(ref _fallbackFailures);

                return;
            }

            try
            {
                var type = error.GetType().FullName
                    ?? "Exception";

                Volatile.Write(ref _lastOrigin, origin.Length <= 128
                    ? origin
                    : origin[..128]);

                Volatile.Write(ref _lastExceptionType, type.Length <= 256
                    ? type
                    : type[..256]);

                // Do not call exception formatters or send messages, bodies or secrets here.
                Trace.WriteLine("Game Studio diagnostic failure: " + LastOrigin + " (" + LastExceptionType + ")");
            }
            catch (Exception)
            {
                // A broken Trace listener must not cause another logging attempt.
                Interlocked.Increment(ref _fallbackFailures);
            }
            finally
            {
                Volatile.Write(ref _reporting, 0);
            }
        }
    }
}
