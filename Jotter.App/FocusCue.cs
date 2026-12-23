using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Jotter.App;

/// <summary>
/// Buttons show their focus highlight only when the focus got there by keyboard. A mouse click focuses a button as well, and WPF
/// gives that focus back when a dialog closes or the window returns from the tray; styled like hover, it looked as if the
/// highlight was stuck. Templates trigger on <c>FocusCue.IsShown</c> instead of <c>IsKeyboardFocused</c>.
/// </summary>
public static class FocusCue
{
    static readonly DependencyPropertyKey IsShownKey = DependencyProperty.RegisterAttachedReadOnly(
        "IsShown", typeof(bool), typeof(FocusCue), new PropertyMetadata(false));

    public static readonly DependencyProperty IsShownProperty = IsShownKey.DependencyProperty;

    public static bool GetIsShown(DependencyObject element) => (bool)element.GetValue(IsShownProperty);

    static FocusCue()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(Got));
        EventManager.RegisterClassHandler(typeof(ButtonBase), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(Lost));
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(MouseDown));
    }

    /// <summary>Call once before the first window, so that no focus change is missed.</summary>
    public static void Register() { }   // the static constructor does the work

    static void Got(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Moved here with Tab or the arrow keys. Otherwise the cue stays as it was (focus given back after a dialog or the tray).
        if (Keyboard.IsKeyDown(Key.Tab) || Keyboard.IsKeyDown(Key.Left) || Keyboard.IsKeyDown(Key.Right)
            || Keyboard.IsKeyDown(Key.Up) || Keyboard.IsKeyDown(Key.Down))
            ((DependencyObject)sender).SetValue(IsShownKey, true);
    }

    static void Lost(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Another window taking the focus (dialog, other app, tray) keeps the cue for the return; moving on inside the window ends it.
        var button = (DependencyObject)sender;
        if (e.NewFocus is DependencyObject next && Window.GetWindow(next) == Window.GetWindow(button))
            button.ClearValue(IsShownKey);
    }

    static void MouseDown(object sender, MouseButtonEventArgs e) => ((DependencyObject)sender).ClearValue(IsShownKey);
}
