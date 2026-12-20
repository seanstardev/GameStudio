using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace GameStudio.App
{
    /// <summary>Installs the Studio theme and ties the document processing service to the main window lifetime.</summary>
    internal sealed class StudioApp : Application
    {
        public override void Initialize()
        {
            base.Styles.Add(new FluentTheme());
            base.Styles.Add(StudioStyles.Create());
            base.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (base.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow = CreateMainWindow();

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>Keep one service alive while the window finishes admitted saves and closes its games.</summary>
        internal static MainWindowView CreateMainWindow()
        {
            var disabled = DevelopmentSwitches.DisableWebViewsForTesting;
            if (disabled)
                return new MainWindowView();

            EngineBridgeService.Start();

            try
            {
                var window = new MainWindowView();
                window.Closed += (_, _) => EngineBridgeService.Stop();

                return window;
            }
            catch
            {
                // A failed constructor cannot raise Closed.
                EngineBridgeService.Stop();

                throw;
            }
        }
    }
}
