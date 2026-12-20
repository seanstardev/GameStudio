using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class ConfirmationOverlay
    {
        private readonly GameDialogView _dialog;
        private readonly Button _safe;
        private bool _confirmed;

        public ConfirmationOverlay(string identity, string title, string message, string safeLabel, Button action)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            ArgumentException.ThrowIfNullOrWhiteSpace(title);
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            ArgumentException.ThrowIfNullOrWhiteSpace(safeLabel);
            ArgumentNullException.ThrowIfNull(action);

            var content = new StackPanel { Spacing = 20 };
            _dialog = new GameDialogView(title, content, () => false, StudioIcons.ActivityFault) { CardWidth = DialogLayout.DecisionWidth };
            AutomationProperties.SetAutomationId(_dialog, identity);
            content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });

            _safe = new Button { Content = StudioIcons.Label(safeLabel, StudioIcons.LeftArrow), IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(_safe, safeLabel);
            ActionButtonStyle.Neutral(_safe);
            _safe.Click += (_, _) => _dialog.Complete();
            action.HorizontalAlignment = HorizontalAlignment.Stretch;

            action.Click += (_, _) =>
            {
                _confirmed = true;
                _dialog.Complete();
            };

            _dialog.SetFooter(DialogLayout.Decision(_safe, action));
            _dialog.Opened += (_, _) => _safe.Focus();
        }

        public void SetSafeIdentity(string identity)
            => AutomationProperties.SetAutomationId(_safe, identity);

        public async Task<bool> ShowOwnedAsync(Window owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            await _dialog.ShowOwnedAsync(owner);

            return _confirmed;
        }

        public void Raise()
        {
            if (_dialog.IsVisible == false)
                return;

            _dialog.Activate();
            _safe.Focus();
        }
    }
}
