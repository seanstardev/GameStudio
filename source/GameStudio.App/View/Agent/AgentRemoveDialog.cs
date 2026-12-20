using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal sealed class AgentRemoveDialog
    {
        private readonly ConfirmationOverlay _confirmation;

        public AgentRemoveDialog(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var remove = new Button { Content = StudioIcons.Label("Remove agent", StudioIcons.Bin, 14, 6) };
            ActionButtonStyle.Danger(remove);
            AutomationProperties.SetAutomationId(remove, "AgentRemoveConfirm");

            _confirmation = new ConfirmationOverlay("AgentRemoveDialog", "Remove agent?",
                "Remove “" + name + "”? Removal takes effect immediately, even if you later cancel settings."
                + "\n\nOther unsaved settings will not be saved.", "Keep agent", remove);

            _confirmation.SetSafeIdentity("AgentRemoveCancel");
        }

        public Task<bool> ShowOwnedAsync(Window owner)
            => _confirmation.ShowOwnedAsync(owner);
    }
}
