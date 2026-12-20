using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    // Application-owned colour palette. Shared brushes update existing and future views together.
    /// <summary>Supplies the active palette and resolves theme-specific brushes.</summary>
    internal static class StudioTheme
    {
        private static readonly Dictionary<string, SolidColorBrush> Brushes = new(StringComparer.OrdinalIgnoreCase);
        private static Func<Color, Color>? _runtimePalette;
        private const string DefaultName = "Default";
        public static string Name { get; private set; } = DefaultName;
        private static Color _background = Colour(Color.Parse("#0B121D"));

        private static readonly ReadOnlyCollection<string> ThemeNames = Array.AsReadOnly(new[]
        {
            DefaultName,
            "Midnight",
            "Forest",
            "Plum",
            "Ocean",
            "Copper",
            "Rose"
        });

        private static readonly string[] WrapperColours =
        {
            "#020617",
            "#020617b8",
            "#07101e",
            "#08111f",
            "#081725ed",
            "#0a1423",
            "#0b1525",
            "#0b1624",
            "#0f172a",
            "#0f172aef",
            "#101d30",
            "#101e2d",
            "#10293c",
            "#11263a",
            "#163b50",
            "#183e54",
            "#1a2e43",
            "#1e293b",
            "#21536c",
            "#28718b",
            "#30212a",
            "#30475e",
            "#31465e",
            "#334155",
            "#33465e",
            "#33465f",
            "#33758d",
            "#344f68",
            "#405674",
            "#475569",
            "#65c9df",
            "#67e8f9",
            "#68d8ed",
            "#6bd3e3",
            "#7892ab",
            "#79dbf21a",
            "#7b9bb7",
            "#80dfef",
            "#85584c",
            "#87dfed",
            "#91abc6",
            "#96adc3",
            "#9bcce9",
            "#9fb3cb",
            "#a2b7cb",
            "#a6bad2",
            "#a9bed4",
            "#b4f0fb",
            "#b8f4ff",
            "#bed3ec",
            "#c6d5e7",
            "#e2e8f0",
            "#eef7ff",
            "#f1c6ba",
            "#f1f5f9",
            "#f6c97d",
            "#ffc978",
        };

        private static readonly Regex CssColours = new("#[0-9a-fA-F]{6}(?:[0-9a-fA-F]{2})?\\b", RegexOptions.CultureInvariant);
        public static IReadOnlyList<string> Names
            => ThemeNames;

        private static WrapperThemeDto _wrapperTheme = CreateWrapperTheme(0);

        public static WrapperThemeDto Wrapper
            => Volatile.Read(ref _wrapperTheme);

        public static event Action? ChangedEvt;

        public static string Resolve(string? name)
        {
            foreach (var candidate in ThemeNames)
            {
                if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }

            return DefaultName;
        }

        public static SolidColorBrush Brush(string source)
        {
            ArgumentNullException.ThrowIfNull(source);
            Dispatcher.UIThread.VerifyAccess();
            if (Brushes.TryGetValue(source, out var brush))
                return brush;

            brush = new SolidColorBrush(Colour(Color.Parse(source)));
            Brushes.Add(source, brush);

            return brush;
        }

        public static void Select(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            Dispatcher.UIThread.VerifyAccess();
            name = Resolve(name);
            if (Name == name && _runtimePalette == null)
                return;

            ApplyPalette(name, null);
        }

        // A palette can change while its display name stays the same.
        public static void ApplyPalette(string name, Func<Color, Color>? palette)
        {
            Dispatcher.UIThread.VerifyAccess();
            Name = name;
            _runtimePalette = palette;
            _background = Colour(Color.Parse("#0B121D"));
            foreach (var pair in new List<KeyValuePair<string, SolidColorBrush>>(Brushes))
                pair.Value.Color = Colour(Color.Parse(pair.Key));
            Volatile.Write(ref _wrapperTheme, CreateWrapperTheme(_wrapperTheme.Version + 1));
            ChangedEvt?.Invoke();
        }

        public static bool UsesDefaultPalette
            => Name == DefaultName && _runtimePalette == null;

        public static Color Background
            => _background;

        public static Color Colour(Color source)
        {
            if (_runtimePalette != null)
                return _runtimePalette(source);

            var hsl = source.ToHsl();
            // Keep status colours, ratings and artwork accents outside the shell's blue family.
            if (Name == "Midnight" || hsl.H < 185 || hsl.H > 250 || hsl.S < 0.08)
                return source;

            var hue = Name switch
            {
                "Forest" => 155d,
                "Plum" => 280d,
                "Ocean" => 195d,
                "Copper" => 28d,
                "Rose" => 340d,
                _ => 220d
            };

            var saturation = Name == DefaultName
                ? hsl.S * 0.06
                : hsl.S * 0.68;

            return new HslColor(hsl.A, hue, saturation, hsl.L).ToRgb();
        }

        private static WrapperThemeDto CreateWrapperTheme(long version)
        {
            var colours = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var colour in WrapperColours)
                colours.Add(colour, Css(colour));

            return new WrapperThemeDto(Name, version, colours);
        }

        public static string Css(string source)
        {
            ArgumentNullException.ThrowIfNull(source);

            return CssColours.Replace(source, match =>
            {
                var colour = Colour(Color.Parse(match.Value[..7]));

                return "#" + colour.R.ToString("X2") + colour.G.ToString("X2") + colour.B.ToString("X2") + match.Value[7..];
            });
        }
    }
}
