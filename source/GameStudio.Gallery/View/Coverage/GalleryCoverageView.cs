using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Shows how the available samples cover Studio controls.</summary>
    internal static class GalleryCoverageView
    {
        public static void Show(Window owner, IReadOnlyList<GalleryScene> scenes)
        {
            var folder = PreviewCache.Folder(StudioTheme.Name);

            var seen = scenes.Where(x => File.Exists(PreviewCache.FileName(x, StudioTheme.Name))).SelectMany(x =>
            {
                var path = PreviewCache.FileName(x, StudioTheme.Name) + ".types";

                return (File.Exists(path)
                    ? File.ReadAllLines(path)
                    : Array.Empty<string>()).Append(x.Source);
            }).ToHashSet();

            var candidates = typeof(StudioTheme).Assembly.GetTypes()
                .Where(t => !t.IsNested && (t.Name.EndsWith("View", StringComparison.Ordinal) || t.Name.EndsWith("Dialog", StringComparison.Ordinal)))
                .Select(t => t.Name).Order().ToArray();

            var lines = candidates.Select(name => (seen.Contains(name)
                 ? "✓    "
                 : "—    ") + name);

            var errors = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.error").Select(path => Path.GetFileName(path) + Environment.NewLine + File.ReadAllText(path))
                : Array.Empty<string>();

            var report = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, Margin = new Thickness(12),
                Text = "Registered or found in rendered controls. Dashes need review.\n\n" + string.Join(Environment.NewLine, errors.Concat(lines))
            };

            new Window { Title = "Gallery coverage", Width = 510, Height = 540, Content = report, WindowStartupLocation = WindowStartupLocation.CenterOwner }.Show(owner);
        }
    }
}
