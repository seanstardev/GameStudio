using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GameStudio.App.ClipboardNativeTests
{
    /// <summary>Exercises the native Windows clipboard adapter in a dedicated test process.</summary>
    internal static class Program
    {
        public static int Main()
        {
            var originalStation = GetProcessWindowStation();
            var originalDesktop = GetThreadDesktop(GetCurrentThreadId());
            var station = CreateWindowStation("SCG-clipboard-test-" + Guid.NewGuid().ToString("N"), 0, 0x37f, IntPtr.Zero);
            if (station == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Cannot create an isolated clipboard station; the real clipboard was not touched.");

            IntPtr desktop = IntPtr.Zero;
            IntPtr window = IntPtr.Zero;
            DiffClipboardMonitor? monitor = null;

            try
            {
                Check(SetProcessWindowStation(station));
                desktop = CreateDesktop("Default", IntPtr.Zero, IntPtr.Zero, 0, 0x1ff, IntPtr.Zero);
                Check(desktop != IntPtr.Zero);
                Check(SetThreadDesktop(desktop));
                window = CreateWindowEx(0, "STATIC", "Private clipboard fixture", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Check(window != IntPtr.Zero);
                var source = new WindowsClipboardTextSource();
                Empty(window);
                Require(source.Read().Status == ClipboardTextReadStatusEnum.Empty,
                    "Native clipboard ignores empty/non-text data in an isolated window station");

                const string patch = "*** Begin Patch\n*** Add File: agents_docs/clipboard.md\n+Unicode ✓\n*** End Patch\n";

                const string marked = "GAMESTUDIO_DIFF_BEGIN:diff-native-clipboard\n" + patch
                    + "GAMESTUDIO_DIFF_END:diff-native-clipboard";

                Write(window, marked);
                var read = source.Read();
                Require(read.Status == ClipboardTextReadStatusEnum.Read && read.Text == marked && read.Sequence == source.Sequence,
                    "Native clipboard reads exact UTF-16 text and its change sequence");
                var before = source.Sequence;
                Write(window, marked + "\n");
                Require(source.Sequence != before && source.Read().Text == marked + "\n",
                    "A real clipboard copy changes the sequence and preserves whitespace");

                using var held = new ManualResetEventSlim(false);
                using var release = new ManualResetEventSlim(false);
                Exception? holderFailure = null;

                var holder = new Thread(() =>
                {
                    var opened = false;

                    try
                    {
                        Check(OpenClipboard(window));
                        opened = true;
                        held.Set();
                        release.Wait(TimeSpan.FromSeconds(5));
                    }
                    catch (Exception error)
                    {
                        holderFailure = error;
                        held.Set();
                    }
                    finally
                    {
                        if (opened)
                            CloseClipboard();
                    }
                }) { IsBackground = true };

                holder.Start();

                try
                {
                    Require(held.Wait(TimeSpan.FromSeconds(5)) && holderFailure == null,
                        "Private clipboard contention fixture acquires its own clipboard");
                    Require(source.Read().Status == ClipboardTextReadStatusEnum.Busy,
                        "Clipboard contention is a normal nonblocking result");
                }
                finally
                {
                    release.Set();
                    if (holder.Join(TimeSpan.FromSeconds(5)) == false)
                        Environment.Exit(1);
                }

                var second = marked.Replace("diff-native-clipboard", "diff-native-second");
                Write(window, marked + "\n" + second);
                monitor = new DiffClipboardMonitor(source);
                var batches = new ConcurrentQueue<System.Collections.Generic.IReadOnlyList<DiffClipboardMatchDto>>();
                using var delivered = new AutoResetEvent(false);

                monitor.CandidatesReadyEvt += matches =>
                {
                    batches.Enqueue(matches);
                    delivered.Set();
                };

                var firstRequest = new DiffClipboardRequestDto("diff-native-clipboard", "prompt", "activity-first");
                var secondRequest = new DiffClipboardRequestDto("diff-native-second", "prompt", "activity-second");

                monitor.SetRequests(new[] { firstRequest });

                Require(delivered.WaitOne(1100) == false,
                    "A new listener ignores a matching patch already on the clipboard");

                Write(window, marked + "\n" + second);

                Require(delivered.WaitOne(TimeSpan.FromSeconds(5)) && batches.TryDequeue(out var firstBatch)
                    && firstBatch.Count == 1 && firstBatch[0].DiffId == firstRequest.DiffId,
                    "Copying identical text after request start is accepted");

                monitor.SetRequests(new[]
                {
                    firstRequest,
                    secondRequest
                });

                Require(delivered.WaitOne(1100) == false,
                    "Adding another listener neither imports its stale patch nor replays the existing listener");

                Write(window, marked + "\n" + second);

                Require(delivered.WaitOne(TimeSpan.FromSeconds(5)) && batches.TryDequeue(out var batch)
                    && batch.Count == 2
                    && batch.Any(item => item.DiffId == "diff-native-clipboard" && item.Candidates.Single() == patch)
                    && batch.Any(item => item.DiffId == "diff-native-second" && item.Candidates.Single() == patch),
                    "Real background clipboard monitoring matches every pending request in one copied batch");

                monitor.SetRequests(new[]
                {
                    new DiffClipboardRequestDto(firstRequest.DiffId, firstRequest.Prompt, "activity-replacement"),
                    secondRequest
                });

                Require(delivered.WaitOne(1100) == false,
                    "A replacement activity with the same routing ID and prompt receives a fresh baseline");

                Write(window, marked + "\n" + second);

                Require(delivered.WaitOne(TimeSpan.FromSeconds(5)) && batches.TryDequeue(out var replacementBatch)
                    && replacementBatch.Count == 2,
                    "Replacement and existing listeners both receive the next deliberate copy");

                monitor.Dispose();
                if (monitor.Completion.Wait(TimeSpan.FromSeconds(5)) == false)
                    throw new TimeoutException(
                        "The private clipboard monitor did not release ownership.");
                monitor = null;

                Write(window, new string('x', DiffClipboardParser.MaxTextCharacters + 2));
                Require(source.Read().Status == ClipboardTextReadStatusEnum.TooLarge,
                    "The native reader rejects oversized clipboard memory before copying it");
                Write(window, "ordinary clipboard text");
                Require(source.Read().Text == "ordinary clipboard text",
                    "Native clipboard reading never clears or rewrites the source");

                Console.WriteLine("PASS Clipboard integration used a separate non-interactive window station; the user's clipboard was never opened.");
                return 0;
            }
            catch (Exception error)
            {
                Console.WriteLine(error);
                return 1;
            }
            finally
            {
                monitor?.Dispose();
                // Never restore the interactive station while a test worker may read it.
                if (monitor != null && monitor.Completion.Wait(TimeSpan.FromSeconds(5)) == false)
                    Environment.Exit(1);

                if (window != IntPtr.Zero)
                    DestroyWindow(window);
                if (SetProcessWindowStation(originalStation) == false || SetThreadDesktop(originalDesktop) == false)
                    Environment.Exit(1);
                if (desktop != IntPtr.Zero && CloseDesktop(desktop) == false)
                    Environment.Exit(1);
                if (CloseWindowStation(station) == false)
                    Environment.Exit(1);
            }
        }

        private static void Empty(IntPtr window)
        {
            Check(OpenClipboard(window));

            try
            {
                Check(EmptyClipboard());
            }
            finally
            {
                CloseClipboard();
            }
        }

        private static void Write(IntPtr window, string text)
        {
            var bytes = Encoding.Unicode.GetBytes(text + '\0');
            var memory = GlobalAlloc(2, new UIntPtr((uint)bytes.Length));
            Check(memory != IntPtr.Zero);
            var transferred = false;

            try
            {
                var pointer = GlobalLock(memory);
                Check(pointer != IntPtr.Zero);
                Marshal.Copy(bytes, 0, pointer, bytes.Length);
                GlobalUnlock(memory);
                Check(OpenClipboard(window));

                try
                {
                    Check(EmptyClipboard());
                    Check(SetClipboardData(13, memory) != IntPtr.Zero);
                    transferred = true;
                }
                finally
                {
                    CloseClipboard();
                }
            }
            finally
            {
                if (transferred == false)
                    GlobalFree(memory);
            }
        }

        private static void Check(bool result)
        {
            if (result == false)
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Private clipboard fixture native call failed.");
        }

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new Exception(message);

            Console.WriteLine("PASS " + message);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr security);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessWindowStation(IntPtr station);

        [DllImport("user32.dll")]
        private static extern IntPtr GetProcessWindowStation();

        [DllImport("user32.dll")]
        private static extern IntPtr GetThreadDesktop(uint thread);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetThreadDesktop(IntPtr desktop);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseWindowStation(IntPtr station);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenClipboard(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint format, IntPtr data);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr memory);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalUnlock(IntPtr memory);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalFree(IntPtr memory);
    }
}
