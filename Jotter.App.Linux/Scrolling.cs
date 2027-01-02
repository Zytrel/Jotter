using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Jotter.App;

static class Scrolling
{
    /// <summary>The part of a list or text box that scrolls; null before it was drawn.</summary>
    public static ScrollViewer? Of(Control control) => control.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
}
