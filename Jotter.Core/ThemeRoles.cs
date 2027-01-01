namespace Jotter.Core;

/// <summary>
/// What a theme in colors gives each part of the window: the names are those of the brushes in Themes/Dark.xaml and Light.xaml
/// (and ModernDark.xaml, ModernLight.xaml), which hold the same for the dark and the light theme. A name that is missing here stays
/// as it is there: with the background and the gold of one of the two, "Custom" looks just like that theme.
/// </summary>
/// <param name="Solid">0xAARRGGBB.</param>
/// <param name="Gradients">From the top to the bottom.</param>
public sealed record ThemeRoles(IReadOnlyDictionary<string, int> Solid, IReadOnlyDictionary<string, (int Top, int Bottom)> Gradients)
{
    const int Transparent = 0;
    /// <summary>How much of Secondary lies behind the bars of a waveform where nobody speaks.</summary>
    const int PauseAlpha = 0x26;
    /// <summary>How much of Primary a small round button takes on while it is pressed.</summary>
    const double Pressed = 0.1;

    public static ThemeRoles Of(AppColors colors, bool modern)
    {
        var solid = new Dictionary<string, int>();
        var gradients = new Dictionary<string, (int, int)>();
        var p = PageColors.For(colors.Page);
        var dark = PageColors.IsDark(p.Page);
        var ready = p.Page is AppColors.Graphite or AppColors.LightPage;

        if (!ready)
        {
            solid["Bg"] = p.Page;
            solid["Panel"] = p.Panel;
            solid["Field"] = modern || !dark ? p.Raised : ColorMath.Mix(p.Panel, p.Raised, 0.5);
            solid["Line"] = p.Line;
            solid["Text"] = p.Ink;
            solid["Muted"] = p.Muted;
            solid["Wave"] = p.Wave;
            solid["Hover"] = Hover(p, dark);
            solid["Danger"] = p.Danger;
            solid["StatusOn"] = ColorShades.Visible(dark ? 0x5CCB7A : 0x1E7B3A, [p.Page, p.Panel, p.Raised], ColorShades.MarkContrast);
            solid["StatusIdle"] = solid["ChipLine"] = ColorMath.Mix(p.Page, p.Ink, 0.4);
            solid["ScrollThumb"] = ColorMath.Mix(p.Page, p.Ink, 0.22);
            solid["ScrollThumbHover"] = ColorMath.Mix(p.Page, p.Ink, 0.37);
            solid["ListBack"] = solid["BarBack"] = modern ? p.Page : p.Panel;
            solid["BarLine"] = modern ? Transparent : p.Line;
            solid["SearchBack"] = modern ? p.Raised : p.Panel;
            solid["FieldLine"] = modern ? p.Raised : p.Line;
            solid["PlayerBack"] = modern ? p.Panel : p.Page;
            solid["SpeedLine"] = modern ? Transparent : p.Line;
            if (!modern) { solid["GroupText"] = p.Muted; solid["SpeedText"] = p.Ink; }
        }

        ColorShades Shades(int color) => ColorShades.Of(color, p.Page, p.Panel, p.Raised, p.Wave);
        if (!ready || colors.Primary != AppColors.Gold)
        {
            var s = Shades(colors.Primary);
            (solid["Primary"], solid["OnPrimary"]) = (s.Mark, s.OnMark);
            (solid["PrimaryFill"], solid["OnPrimaryFill"]) = (s.Fill, s.OnFill);
            solid["PrimaryText"] = s.Text;
            solid["Selected"] = s.Selected;
            if (modern) solid["SpeedText"] = s.Text;
            var side = SideColors.Of(p.Page, s.Text);
            solid["DiscSign"] = side.Sign;
            gradients["Disc"] = (side.High, side.Low);
            gradients["DiscPressed"] = (ColorMath.Mix(side.High, s.Mark, Pressed), ColorMath.Mix(side.Low, s.Mark, Pressed));
            gradients["PrimaryRim"] = (s.High, s.Low);
            gradients["PrimarySign"] = dark ? (ColorMath.Mix(side.Sign, ColorMath.White, 0.24), side.Sign) : (s.Mark, side.Sign);
        }
        if (!ready || colors.Secondary != AppColors.Gold)
        {
            var s = Shades(colors.Secondary);
            (solid["Secondary"], solid["OnSecondary"]) = (s.Mark, s.OnMark);
            solid["SecondaryText"] = s.Text;
            solid["SecondaryQuiet"] = s.Quiet;
            solid["WaveLoud"] = s.Loud;
            solid["WavePause"] = PauseAlpha << 24 | (s.Mark & 0xFFFFFF);
            if (modern) solid["GroupText"] = s.Text;
        }
        return new(solid, gradients);
    }

    /// <summary>Under the mouse: a step further from the page than the cards, as in the two themes, as long as words can be read on it.</summary>
    static int Hover(PageColors p, bool dark)
    {
        if (!dark) return p.Tonal;
        var further = ColorMath.Mix(p.Page, ColorMath.Luminance(p.Tonal) >= ColorMath.Luminance(p.Page) ? ColorMath.White : ColorMath.Black, 0.095);
        return ColorMath.Contrast(p.Ink, further) >= ColorShades.TextContrast && ColorMath.Contrast(p.Muted, further) >= 4 ? further : p.Tonal;
    }
}
