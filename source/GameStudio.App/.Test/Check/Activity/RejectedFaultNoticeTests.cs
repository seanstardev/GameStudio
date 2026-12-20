using System;

namespace GameStudio.App
{
    internal static class RejectedFaultNoticeTests
    {
        public static void Run()
        {
            var clock = new Clock();
            var notices = new RejectedFaultNoticeModel(clock);
            const string key = "binding:edit";
            Check(notices.SuppressionReason(key, false) == null, "Previously unreported faults remain eligible");
            notices.RecordPublished(key);
            Check(notices.SuppressionReason(key, true) == "same-fault-within-receipt-window", "Rapid same-body observations are coalesced across acquisition routes");
            Check(notices.SuppressionReason("other-binding:edit", true) == null, "Identical edits in another game-agent binding retain independent notifications");
            Check(notices.SuppressionReason("binding:new-edit", true) == null, "A genuinely different invalid patch is never hidden by the duplicate window");
            clock.Advance(TimeSpan.FromMinutes(5));
            Check(notices.SuppressionReason(key, false) == "unchanged-rejected-version", "An unrelated page change cannot re-alert an old unchanged candidate even much later");
            Check(notices.SuppressionReason(key, true) == null, "A genuine later explicit repost remains eligible");
            for (var index = 0; index < 512; index++)
                notices.RecordPublished("binding:bounded-" + index);

            Check(notices.SuppressionReason(key, false) == null,
                "Notification memory evicts the oldest identity at its bounded capacity");
            Check(notices.SuppressionReason("binding:bounded-511", false) != null,
                "Recent notification identities survive bounded history eviction");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new Exception(message);

            Console.WriteLine("PASS " + message);
        }

        private sealed class Clock : TimeProvider
        {
            private long _ticks;
            public override long TimestampFrequency
                => TimeSpan.TicksPerSecond;

            public override long GetTimestamp()
                => _ticks;

            public void Advance(TimeSpan duration)
                => _ticks += duration.Ticks;
        }
    }
}
