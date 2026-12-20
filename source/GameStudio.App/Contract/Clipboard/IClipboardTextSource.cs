namespace GameStudio.App
{
    /// <summary>Exposes clipboard sequence and text reads independently of the operating system.</summary>
    internal interface IClipboardTextSource
    {
        uint Sequence { get; }
        ClipboardTextReadDto Read();
    }
}
