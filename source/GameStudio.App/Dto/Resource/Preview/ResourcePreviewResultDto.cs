namespace GameStudio.App
{
    internal sealed class ResourcePreviewResultDto
    {
        internal ResourcePreviewOutcomeEnum Outcome { get; }
        internal string? Name { get; }

        internal ResourcePreviewResultDto(ResourcePreviewOutcomeEnum outcome, string? name = null)
        {
            Outcome = outcome;
            Name = name;
        }
    }
}
