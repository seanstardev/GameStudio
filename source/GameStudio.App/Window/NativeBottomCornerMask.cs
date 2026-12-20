using System;
using System.Runtime.InteropServices;

namespace GameStudio.App
{
    internal sealed class NativeBottomCornerMask
    {
        private IntPtr _window;
        private int _width;
        private int _height;
        private int _radius;
        private int _rightClip;
        private bool _updating;

        public bool HasRegion
            => _radius > 0 || _rightClip > 0;

        public bool Apply(IntPtr window, int width, int height, int radius, int rightClip = 0)
        {
            if (window == IntPtr.Zero || width <= 0 || height <= 0)
                return false;
            rightClip = Math.Clamp(rightClip, 0, width);
            radius = Math.Clamp(radius, 0, Math.Min(width, height) / 2);
            if (_updating || (_window == window && _width == width && _height == height && _radius == radius && _rightClip == rightClip))
                return true;
            _updating = true;

            try
            {
                if (ApplyCore(window, width, height, radius, rightClip) == false)
                    return false;
                _window = window;
                _width = width;
                _height = height;
                _radius = radius;
                _rightClip = rightClip;

                return true;
            }
            finally
            {
                _updating = false;
            }
        }

        public void Reset()
        {
            _window = IntPtr.Zero;
            _width = _height = _radius = _rightClip = 0;
        }

        private static bool ApplyCore(IntPtr window, int width, int height, int radius, int rightClip)
        {
            if (radius == 0 && rightClip == 0)
                return SetWindowRgn(window, IntPtr.Zero, true) != 0;

            // GDI rounds inward by one pixel; include the last client row/column.
            var rounded = radius == 0
                ? CreateRectRgn(0, 0, width, height)
                : CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);

            var clipping = CreateRectRgn(0, 0, width - rightClip, height);
            var squareTop = CreateRectRgn(0, 0, width, height - radius);

            try
            {
                if (rounded == IntPtr.Zero || squareTop == IntPtr.Zero || CombineRgn(rounded, rounded, squareTop, 2) == 0)
                    return false;
                if (clipping == IntPtr.Zero || CombineRgn(rounded, rounded, clipping, 1) == 0)
                    return false;
                if (SetWindowRgn(window, rounded, true) == 0)
                    return false;
                // Successful SetWindowRgn transfers ownership to Windows.
                rounded = IntPtr.Zero;

                return true;
            }
            finally
            {
                if (rounded != IntPtr.Zero)
                    DeleteObject(rounded);
                if (clipping != IntPtr.Zero)
                    DeleteObject(clipping);
                if (squareTop != IntPtr.Zero)
                    DeleteObject(squareTop);
            }
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr window, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        private static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr value);
    }
}
