using System;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class BrowserPostingTransportTests
    {
        public static async Task RunAsync()
        {
            var transport = new BrowserPostingTransport(TimeSpan.FromMilliseconds(60));
            var blocked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            Task<string> Send()
            {
                calls++;
                return blocked.Task;
            }

            try
            {
                await transport.SendAsync(Send).WaitAsync(TimeSpan.FromSeconds(2));
                throw new Exception("A stalled post held its caller indefinitely.");
            }
            catch (TimeoutException error)
            {
                if (error.Message.Contains("not acknowledged", StringComparison.Ordinal) == false
                    || error.Message.Contains("stopped responding", StringComparison.Ordinal)
                    || error.Message.Contains("frozen", StringComparison.Ordinal))
                    throw new Exception("A local acknowledgement deadline misdiagnosed the provider as frozen.");

                Console.WriteLine("PASS Stalled browser posting releases its caller after the local input deadline");
            }

            try
            {
                await transport.SendAsync(Send);
                throw new Exception("A duplicate post was sent while the original command remained pending.");
            }
            catch (InvalidOperationException)
            {
                if (calls != 1)
                    throw new Exception("Duplicate native input was dispatched.");
                Console.WriteLine("PASS Timed-out native input is retained and never automatically duplicated");
            }
            blocked.TrySetResult("late completion");
            var next = await transport.SendAsync(() => Task.FromResult("next post"));
            if (next != "next post")
                throw new Exception("Posting did not recover after the old command finished.");
            Console.WriteLine("PASS Posting recovers after the original native operation completes");
        }
    }
}
