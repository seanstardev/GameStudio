using Avalonia;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace GameStudio.App.NativeUiTests
{
    /// <summary>Provides the Avalonia application and theme used by native control checks.</summary>
    internal sealed class TestApp : Application
    {
        public override void Initialize()
        {
            base.Styles.Add(new FluentTheme());
            base.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }
}
