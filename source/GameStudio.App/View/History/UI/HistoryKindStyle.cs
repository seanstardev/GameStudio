using System;

namespace GameStudio.App
{
    internal static class HistoryKindStyle
    {
        public static string Title(string kind)
        {
            ArgumentNullException.ThrowIfNull(kind);

            return kind switch
            {
                "regular" => "Game update",
                "data" => "Data update",
                _ => kind.Length == 0
                    ? "Game update"
                    : char.ToUpperInvariant(kind[0]) + kind[1..]
            };
        }

        public static string Icon(string kind)
        {
            ArgumentNullException.ThrowIfNull(kind);

            return kind switch
            {
                "data" => StudioIcons.DataChange,
                _ => StudioIcons.Change
            };
        }
    }
}
