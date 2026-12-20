using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace GameStudio.App
{
    internal sealed class AgentResourceMarkerView : Border
    {
        public AgentResourceMarkerView(AgentDefinitionDto agent)
        {
            ArgumentNullException.ThrowIfNull(agent);

            base.IsVisible = agent.PreferForResources;
            base.VerticalAlignment = VerticalAlignment.Center;
            base.Child = StudioIcons.Create(StudioIcons.ResourceTiles, PromptRequestStyle.ResourceBrush, 14);
            AutomationProperties.SetName(this, "Preferred for resources");
            AutomationProperties.SetAutomationId(this, "AgentResourceMarker-" + agent.Id);
        }
    }
}
