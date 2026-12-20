namespace GameStudio.App
{
    /// <summary>Exposes Engine source formatting and line counting to the Studio request composer.</summary>
    internal static class ProjectSourceExport
    {
        public const string ReferenceUid = "scg-reference";

        public static string Section(string path, string text)
            => GameStudio.Engine.SourceExport.Section(path, text);

        public static int LineCount(string text)
            => GameStudio.Engine.SourceExport.LineCount(text);
    }
}
