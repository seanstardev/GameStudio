using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameStudio.App
{
    // A single Avalonia WindowIcon gives both Windows icon slots the same raster.
    /// <summary>Supplies the window icons used by Studio and Studio Explorer.</summary>
    internal sealed class StudioWindowIcons : AvaloniaObject
    {
        public static readonly AttachedProperty<bool> EnabledProperty =
            AvaloniaProperty.RegisterAttached<StudioWindowIcons, Window, bool>("Enabled");

        public static readonly AttachedProperty<string> LogoKeyProperty =
            AvaloniaProperty.RegisterAttached<StudioWindowIcons, Window, string>("LogoKey", StudioBranding.LogoKey);

        private const uint SetIcon = 0x0080;
        private const int SmallIconWidth = 49;
        private const int LargeIconWidth = 11;
        private readonly Window _window;
        private IntPtr _small;
        private IntPtr _large;

        static StudioWindowIcons()
        {
            EnabledProperty.Changed.AddClassHandler<Window>((window, change) =>
            {
                if (change.GetNewValue<bool>())
                    window.Opened += Opened;
                else
                    window.Opened -= Opened;
            });
        }

        private StudioWindowIcons(Window window)
        {
            _window = window
                ?? throw new ArgumentNullException(nameof(window));

            _window.Closed += Closed;
            _window.ScalingChanged += ScalingChanged;
            StudioTheme.ChangedEvt += Update;
            Update();
        }

        private static void Opened(object? sender, EventArgs args)
        {
            if (sender is Window window && window.Icon == null && OperatingSystem.IsWindows())
                _ = new StudioWindowIcons(window);
        }

        private void ScalingChanged(object? sender, EventArgs args)
            => Update();

        private void Update()
        {
            var handle = _window.TryGetPlatformHandle()?.Handle
                ?? IntPtr.Zero;

            if (handle == IntPtr.Zero || Application.Current?.Resources[_window.GetValue(LogoKeyProperty)] is not DrawingImage logo)
                return;

            var dpi = GetDpiForWindow(handle);
            Replace(handle, 0, logo, GetSystemMetricsForDpi(SmallIconWidth, dpi), ref _small);
            Replace(handle, 1, logo, GetSystemMetricsForDpi(LargeIconWidth, dpi), ref _large);
        }

        private static void Replace(IntPtr handle, int slot, DrawingImage logo, int size, ref IntPtr current)
        {
            if (size <= 0)
                return;

            var png = StudioIconRasterizer.Render(logo, size);
            var icon = CreateIconFromResourceEx(png, (uint)png.Length, true, 0x00030000, size, size, 0);
            if (icon == IntPtr.Zero)
                return;

            // Only release handles we created. Windows may return a borrowed class icon.
            SendMessage(handle, SetIcon, slot, icon);
            if (current != IntPtr.Zero)
                DestroyIcon(current);
            current = icon;
        }

        private void Closed(object? sender, EventArgs args)
        {
            StudioTheme.ChangedEvt -= Update;
            _window.ScalingChanged -= ScalingChanged;
            _window.Closed -= Closed;
            if (_small != IntPtr.Zero)
                DestroyIcon(_small);
            if (_large != IntPtr.Zero)
                DestroyIcon(_large);
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        [DllImport("user32.dll")]
        private static extern IntPtr CreateIconFromResourceEx(byte[] data, uint length, bool icon, uint version, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr parameter, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}
