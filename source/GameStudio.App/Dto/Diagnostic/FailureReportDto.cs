using System;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal sealed record FailureReportDto
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public DateTimeOffset CapturedAtUtc { get; } = DateTimeOffset.UtcNow;
        public string Category { get; }
        public string Details { get; }
        public string? Address { get; }

        private FailureReportDto(string category, string details, Uri? address)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(category);
            ArgumentException.ThrowIfNullOrWhiteSpace(details);
            Category = category;
            Details = details;

            Address = address == null
                ? null
                : ErrorDetails.Address(address);
        }

        public static Task<FailureReportDto> CaptureAsync(string category, Exception error, Uri? address = null)
        {
            ArgumentNullException.ThrowIfNull(error);

            return Task.Run(() => new FailureReportDto(category, ErrorDetails.Capture(error), address));
        }
    }
}
