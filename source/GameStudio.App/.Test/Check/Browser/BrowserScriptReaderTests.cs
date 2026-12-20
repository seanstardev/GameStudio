using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class BrowserScriptReaderTests
    {
        public static async Task RunAsync()
        {
            var reader = new BrowserScriptReader();
            var lateFailure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            reader.DiagnosticErrorEvt += error => lateFailure.TrySetResult(error);
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var starts = 0;

            var read = reader.ReadAsync(() =>
            {
                starts++;

                return delayed.Task;
            }, CancellationToken.None);

            await Task.Delay(TimeSpan.FromMilliseconds(5500));
            Check(read.IsCompleted == false && starts == 1, "Hidden-page read survives the former five-second deadline without repeated scans");
            delayed.SetResult("resumed response");
            Check(await read.WaitAsync(TimeSpan.FromSeconds(2)) == "resumed response", "Delayed page response is delivered after resuming");

            using var cancellation = new CancellationTokenSource();
            var oldNativeRead = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var old = reader.ReadAsync(() => oldNativeRead.Task, cancellation.Token);
            cancellation.Cancel();
            await ExpectCancellationAsync(old);
            var nextStarted = false;

            var next = reader.ReadAsync(() =>
            {
                nextStarted = true;

                return Task.FromResult("current response");
            }, CancellationToken.None);

            await Task.Delay(30);
            Check(nextStarted == false, "Cancel does not queue a second browser scan while the native read is stalled");
            oldNativeRead.SetResult("stale candidate");
            Check(await next.WaitAsync(TimeSpan.FromSeconds(2)) == "current response", "A late canceled result cannot become the new request's response");

            using var faultCancellation = new CancellationTokenSource();
            var faultedNativeRead = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var abandoned = reader.ReadAsync(() => faultedNativeRead.Task, faultCancellation.Token);
            faultCancellation.Cancel();
            await ExpectCancellationAsync(abandoned);
            faultedNativeRead.SetException(new InvalidOperationException("old page closed"));
            var reported = await lateFailure.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Check(reported is AggregateException aggregate && aggregate.InnerException?.Message == "old page closed",
                "Late canceled native faults retain their full exception for logging");

            var recovered = await reader.ReadAsync(() => Task.FromResult("fresh page"), CancellationToken.None);
            Check(recovered == "fresh page", "A canceled native fault is observed without failing a later request");

            try
            {
                await reader.ReadAsync(() => Task.FromException<string>(new InvalidOperationException("active fault")), CancellationToken.None);

                throw new InvalidOperationException(
                    "An active browser fault was suppressed.");
            }
            catch (InvalidOperationException error) when (error.Message == "active fault")
            {
                Console.WriteLine("PASS Active browser faults remain visible");
            }
        }

        private static async Task ExpectCancellationAsync(Task operation)
        {
            try
            {
                await operation.WaitAsync(TimeSpan.FromSeconds(2));

                throw new InvalidOperationException(
                    "Cancellation did not stop the caller's wait.");
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("PASS A stalled browser read remains immediately cancelable");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
