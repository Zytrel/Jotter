using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Jotter.App;

/// <summary>Small helpers for controls that are built in code.</summary>
static class Looks
{
    /// <summary>The property takes this resource of the theme, and the new one when the theme changes.</summary>
    public static T Follow<T>(this T control, AvaloniaProperty property, string resource) where T : StyledElement
    {
        control[!property] = new DynamicResourceExtension(resource);
        return control;
    }

    /// <summary>One of the looks from Themes/ ("GhostButton").</summary>
    public static ControlTheme Named(string name) => (ControlTheme)Application.Current!.FindResource(name)!;

    public static IBrush Brush(string name) => (IBrush)Application.Current!.FindResource(name)!;

    /// <summary>Calls back at once whenever the text changes. (TextBox.TextChanged comes a moment later, when whoever set the text is done.)</summary>
    public static void OnText(this TextBox box, Action changed) => box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) changed(); };

    /// <summary>Words that open something, underlined as a link of Windows is.</summary>
    public static Button Link(string text, Action click, bool underlined = true)
    {
        var link = new Button { Theme = Named("TextLink"), Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextDecorations = underlined ? TextDecorations.Underline : null } };
        link.Click += (_, _) => click();
        return link;
    }

    public static void Tip(this Control control, object? tip) => ToolTip.SetTip(control, tip);
    public static void Name(this Control control, string name) => Avalonia.Automation.AutomationProperties.SetName(control, name);

    /// <summary>Text that Avalonia may not have yet, as in a TextBox that was just cleared.</summary>
    public static string TextOf(this TextBox box) => box.Text ?? "";
}
