namespace GameStudio.App
{
    internal sealed record ClipboardTextReadDto(ClipboardTextReadStatusEnum Status, uint Sequence, string? Text = null);
}
