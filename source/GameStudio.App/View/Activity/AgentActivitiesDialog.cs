using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal sealed class AgentActivitiesDialog
    {
        private readonly ConfirmationOverlay _confirmation;

        public AgentActivitiesDialog(string agents, int patches, int resources)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agents);
            ArgumentOutOfRangeException.ThrowIfNegative(patches);
            ArgumentOutOfRangeException.ThrowIfNegative(resources);
            var yes = new Button { Content = StudioIcons.Label("Cancel activities", StudioIcons.Stop) };
            ActionButtonStyle.Amber(yes);
            AutomationProperties.SetAutomationId(yes, "AgentActivitiesYes");

            _confirmation = new ConfirmationOverlay("AgentActivitiesDialog", "Cancel agent activities?",
                "Affected agents: " + agents + "\n\n"
                + CountText.Format(patches, "patch activity", "patch activities") + " and "
                + CountText.Format(resources, "waiting resource request", "waiting resource requests")
                + " will be cancelled across open games."
                + "\n\nAny update being applied will finish first. Collected resources are kept.",
                "Keep activities", yes);

            _confirmation.SetSafeIdentity("AgentActivitiesNo");
        }

        public Task<bool> ShowOwnedAsync(Window owner)
            => _confirmation.ShowOwnedAsync(owner);
    }
}
