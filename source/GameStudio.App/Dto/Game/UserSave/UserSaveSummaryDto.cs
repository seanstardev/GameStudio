using System;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal sealed record UserSaveSummaryDto(int Count, long Bytes, DateTimeOffset? Latest)
    {
        public string Total
            => CountText.Files(Count, Bytes);

        public static async Task<UserSaveSummaryDto> ReadAsync(IProjectStorage storage)
        {
            ArgumentNullException.ThrowIfNull(storage);
            var count = 0;
            long bytes = 0;
            DateTimeOffset? latest = null;
            foreach (var name in await storage.ListAsync("user").ConfigureAwait(false))
            {
                if (name.EndsWith(".json", StringComparison.Ordinal) == false)
                    continue;
                var info = await storage.InspectAsync("user/" + name).ConfigureAwait(false);
                if (info == null)
                    continue;
                count++;
                bytes += info.Length;
                if (latest == null || latest < info.ModifiedAt)
                    latest = info.ModifiedAt;
            }

            return new UserSaveSummaryDto(count, bytes, latest);
        }
    }
}
