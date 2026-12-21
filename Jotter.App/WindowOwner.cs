using System.Windows;

namespace Jotter.App;

/// <summary>
/// The one place where a dialog gets its owner. A dialog can be asked for after the window behind it was closed (an answer to a
/// question that was still open, the end of a download or a background run), and WPF throws when a closed window is made an owner.
/// </summary>
static class WindowOwner
{
    /// <summary>Makes <paramref name="owner"/> the owner when it still exists; otherwise a dialog meant to centre on it centres on the screen.</summary>
    public static T OwnedBy<T>(this T dialog, Window? owner) where T : Window
    {
        // A closed window has no handle any more (IsLoaded can still be true), a window never shown has none yet.
        if (owner != null && PresentationSource.FromVisual(owner) != null) dialog.Owner = owner;
        else if (dialog.WindowStartupLocation == WindowStartupLocation.CenterOwner) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog;
    }
}
