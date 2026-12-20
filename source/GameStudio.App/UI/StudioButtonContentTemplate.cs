using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace GameStudio.App
{
    internal sealed class StudioButtonContentTemplate : IDataTemplate
    {
        public Control? Build(object? data)
        {
            if (data is Control control)
                return control;
            if (data is string caption)
                return new StudioCaptionView { Text = caption };
            if (data == null)
                return null;

            return new TextBlock { Text = data.ToString() };
        }

        public bool Match(object? data)
            => data is string or Control;
    }
}
