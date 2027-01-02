using Avalonia.Controls;

namespace Jotter.App;

/// <summary>A text box for keys and passwords: shows dots, and nothing can be copied out of it.</summary>
public sealed class SecretBox : TextBox
{
    protected override Type StyleKeyOverride => typeof(TextBox);

    public SecretBox()
    {
        PasswordChar = '●';
        this.OnText(() => PasswordChanged?.Invoke(this, EventArgs.Empty));
    }

    public string Password { get => this.TextOf(); set => Text = value; }
    public event EventHandler? PasswordChanged;
}
