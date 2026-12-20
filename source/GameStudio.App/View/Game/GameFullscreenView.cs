using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal sealed class GameFullscreenView
    {
        private readonly Grid _studioLayout;
        private readonly Grid _spanLayout;
        private readonly Control _game;
        private readonly Control[] _chrome;
        private bool[] _visibility = Array.Empty<bool>();
        private int _column;
        private int _columnSpan;
        private int _row;
        private int _rowSpan;

        public bool IsActive { get; private set; }

        public GameFullscreenView(Grid studioLayout, Control game, IReadOnlyList<Control> chrome)
            : this(studioLayout, game, chrome, studioLayout)
        {
        }

        public GameFullscreenView(Grid studioLayout, Control game, IReadOnlyList<Control> chrome, Grid spanLayout)
        {
            ArgumentNullException.ThrowIfNull(studioLayout);
            ArgumentNullException.ThrowIfNull(game);
            ArgumentNullException.ThrowIfNull(chrome);

            if (chrome.Any(control => control == null))
                throw new ArgumentException(
                    "Fullscreen controls must not contain null entries.");

            _studioLayout = studioLayout;

            _spanLayout = spanLayout
                ?? throw new ArgumentNullException(nameof(spanLayout));

            _game = game;
            _chrome = chrome.ToArray();
        }

        public void SetFullscreen(bool fullscreen)
        {
            if (fullscreen == IsActive)
                return;

            if (fullscreen)
            {
                if (_spanLayout.Parent is not Grid workspace)
                    throw new InvalidOperationException(
                        "The studio must be attached before entering fullscreen.");

                _column = Grid.GetColumn(_spanLayout);
                _columnSpan = Grid.GetColumnSpan(_spanLayout);
                _row = Grid.GetRow(_game);
                _rowSpan = Grid.GetRowSpan(_game);
                _visibility = _chrome.Select(control => control.IsVisible).ToArray();
                IsActive = true;

                foreach (var control in _chrome)
                    control.IsVisible = false;

                // Span the existing layout. Native browser controls stay attached throughout.
                Grid.SetColumn(_spanLayout, 0);
                Grid.SetColumnSpan(_spanLayout, Math.Max(1, workspace.ColumnDefinitions.Count));
                Grid.SetRow(_game, 0);
                Grid.SetRowSpan(_game, Math.Max(1, _studioLayout.RowDefinitions.Count));
            }
            else
            {
                IsActive = false;
                Grid.SetColumn(_spanLayout, _column);
                Grid.SetColumnSpan(_spanLayout, _columnSpan);
                Grid.SetRow(_game, _row);
                Grid.SetRowSpan(_game, _rowSpan);

                for (var index = 0; index < _chrome.Length; index++)
                    _chrome[index].IsVisible = _visibility[index];
            }
        }
    }
}
