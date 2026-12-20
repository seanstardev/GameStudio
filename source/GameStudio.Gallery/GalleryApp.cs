using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Installs Studio styling and creates the Gallery window for interactive sessions.</summary>
    internal sealed class GalleryApp : Application
    {
        public override void Initialize()
        {
            Styles.Add(new FluentTheme());
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(StudioStyles.Create());
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow = new GalleryWindowView();
            base.OnFrameworkInitializationCompleted();
        }
    }
}
