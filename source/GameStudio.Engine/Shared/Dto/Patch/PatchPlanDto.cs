using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GameStudio.Engine
{
    public sealed class PatchPlanDto
    {
        public string Html { get; }
        public PatchFormatEnum? SourceFormat { get; }
        public string Summary { get; }
        public GameContainerDto Container { get; }
        public IReadOnlyList<AppliedEditDto> Operations { get; }

        internal PatchPlanDto(string html, string summary, GameContainerDto container, IEnumerable<AppliedEditDto> operations, PatchFormatEnum? sourceFormat = null)
        {
            SourceFormat = sourceFormat;

            Html = html
                ?? throw new ArgumentNullException(nameof(html));

            Summary = summary
                ?? throw new ArgumentNullException(nameof(summary));

            Container = container
                ?? throw new ArgumentNullException(nameof(container));

            if (operations == null)
                throw new ArgumentNullException(nameof(operations));

            Operations = Array.AsReadOnly(operations.ToArray());
        }

        public byte[] CopyHtml()
            => Encoding.UTF8.GetBytes(Html);
    }
}
