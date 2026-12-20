using System;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal static class PromptMenuStyle
    {
        public const double ItemHeight = 60;

        public static void AddHeading(StackPanel menu, string title, string icon)
        {
            ArgumentNullException.ThrowIfNull(menu);
            menu.Children.Add(new StudioDropdownHeadingView(title, icon));
        }
    }
}
