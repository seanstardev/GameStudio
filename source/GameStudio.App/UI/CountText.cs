namespace GameStudio.App
{
    /// <summary>Formats sizes and selects singular or plural labels for visible counts.</summary>
    internal static class CountText
    {
        internal static string Size(long bytes)
            => bytes < 1024
                ? bytes + " B"
                : bytes < 1048576
                    ? (bytes / 1024d).ToString("0.#") + " KiB"
                    : (bytes / 1048576d).ToString("0.#") + " MiB";

        internal static string Files(int count, long bytes)
            => Format(count, "file", "files") + " · " + Size(bytes);

        internal static string Format(long count, string singular, string plural)
            => count + " " + Noun(count, singular, plural);

        internal static string Noun(long count, string singular, string plural)
            => count == 1
                ? singular
                : plural;
    }
}
