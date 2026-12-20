using System;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace GameStudio.Gallery
{
    /// <summary>Defines a sample's dimensions and the factories used to construct its control or open its dialog.</summary>
    internal sealed record GalleryScene(string Group, string Name, int Width, int Height, string Source, Func<Control> Create, Func<Window, Task>? Open = null)
    {
        public bool IsCardOverlay
            => Open != null && Group is "Activity" or "History" or "Resources";
        public string Key
            => Group + " / " + Name;
    }
}
