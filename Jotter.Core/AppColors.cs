namespace Jotter.Core;

// What the themes in colors are made of: the same rules and numbers as AppColors.kt of the Android app, so that a theme looks alike
// on both (testdata/shared/colors.json).

/// <summary>
/// The colors of the theme "Custom" (<see cref="AppTheme.Custom"/>), opaque 0xAARRGGBB. Primary is for what is clicked (record and
/// play, switches, active filters, links), Secondary for what only shows something (dots, stars, icons, headings, waveform).
/// Background is null until "Custom" is chosen for the first time: it then starts with the one on screen. The colors are kept while
/// another theme is chosen, so that switching back brings them again.
/// </summary>
public sealed record AppColors(int Primary = AppColors.Gold, int Secondary = AppColors.Gold, int? Background = null)
{
    /// <summary>The gold of the feather icon: what the two colors start with.</summary>
    public const int Gold = unchecked((int)0xFFE0B050);
    /// <summary>The background of the dark theme.</summary>
    public const int Graphite = unchecked((int)0xFF1B1D20);
    /// <summary>The background of the light theme.</summary>
    public const int LightPage = unchecked((int)0xFFF6F6F7);

    /// <summary>The background, also before one was ever chosen.</summary>
    public int Page => Background ?? Graphite;

    /// <summary>What the settings hold (#RRGGBB); a color that was never chosen is empty.</summary>
    public static AppColors Stored(string? primary, string? secondary, string? background) =>
        new(ColorMath.Parse(primary) ?? Gold, ColorMath.Parse(secondary) ?? Gold, ColorMath.Parse(background));
}

/// <summary>Everything around the two colors, made from a background of the user's own.</summary>
public sealed record PageColors(int Page, int Panel, int Raised, int Tonal, int Line, int Ink, int Muted, int Danger, int Wave)
{
    /// <summary>Whether white words read better on this background than black ones.</summary>
    public static bool IsDark(int background) => ColorMath.Contrast(ColorMath.White, background) >= ColorMath.Contrast(ColorMath.Black, background);

    /// <summary>
    /// Cards and menus stand out from the page as in the two themes: lighter on a dark page; darker, or lighter where they lie on
    /// top, on a light one. On a page of middling brightness that would cost the words their contrast, so there they go the other way.
    /// </summary>
    public static PageColors Of(int background)
    {
        var page = ColorMath.Opaque(background);
        var dark = IsDark(page);
        var (best, other) = dark ? (ColorMath.White, ColorMath.Black) : (ColorMath.Black, ColorMath.White);
        var shares = dark ? new[] { 0.03, 0.07, 0.07 } : [0.04, 0.0, 0.085];
        var towards = shares.All(s => ColorMath.Contrast(best, ColorMath.Mix(page, best, s)) >= ColorShades.TextContrast) ? best : other;
        var panel = ColorMath.Mix(page, towards, shares[0]);
        var raised = dark ? ColorMath.Mix(page, towards, shares[1]) : ColorMath.Mix(page, ColorMath.White, 0.5);
        var tonal = ColorMath.Mix(page, towards, shares[2]);
        int[] areas = [page, panel, raised, tonal];
        var ink = ColorShades.Visible(dark ? LightInk : DarkInk, areas, InkContrast);
        return new(page, panel, raised, tonal, Line: ColorMath.Mix(page, ink, 0.14),
            Ink: ink, Muted: ColorShades.Visible(ColorMath.Mix(ink, page, 0.32), areas, ColorShades.TextContrast),
            Danger: ColorShades.Visible(dark ? LightRed : DarkRed, areas, ColorShades.TextContrast),
            Wave: ColorMath.Mix(page, ink, 0.26));
    }

    /// <summary>The colors of the theme with this background: for graphite and the light page exactly those of the dark and the light theme.</summary>
    public static PageColors For(int background) => ColorMath.Opaque(background) switch
    {
        AppColors.Graphite => DarkTheme,
        AppColors.LightPage => LightTheme,
        var own => Of(own),
    };

    // The same values as in Themes/Dark.xaml and Themes/Light.xaml.
    static readonly PageColors DarkTheme = new(AppColors.Graphite, Rgb(0x222427), Rgb(0x2B2E32), Rgb(0x2B2E32), Rgb(0x35383D), Rgb(0xECEAE4), Rgb(0xA3A6AC), Rgb(0xFF8A80), Rgb(0x4A4E55));
    static readonly PageColors LightTheme = new(AppColors.LightPage, Rgb(0xECEDEF), Rgb(0xFFFFFF), Rgb(0xE1E3E6), Rgb(0xD3D5D9), Rgb(0x1F2124), Rgb(0x5A5D64), Rgb(0xB3261E), Rgb(0xB4B7BD));
    static int Rgb(int color) => ColorMath.Opaque(color);

    const int LightInk = unchecked((int)0xFFECEAE4), DarkInk = unchecked((int)0xFF1F2124);
    const int LightRed = unchecked((int)0xFFFF8A80), DarkRed = unchecked((int)0xFFB3261E);
    /// <summary>What the ink should have; where no color has that much, it is plain white or black.</summary>
    const double InkContrast = 7.0;
}

/// <summary>The small round buttons beside the big one, made from a background of the user's own: a curved disc from High to Low with a sign on it, as on the watch.</summary>
public sealed record SideColors(int High, int Low, int Sign)
{
    /// <summary>The disc on <paramref name="page"/> with a sign of <paramref name="color"/>. It stays close to the page, but never where the sign would be hard to see.</summary>
    public static SideColors Of(int page, int color)
    {
        var dark = PageColors.IsDark(page);
        bool Shows(int area) => ColorMath.Contrast(dark ? ColorMath.White : ColorMath.Black, area) >= ColorShades.TextContrast;
        // Lighter at the top by the same amount on every page, as far as there is room up to white.
        var darkest = Math.Min((page >> 16) & 0xFF, Math.Min((page >> 8) & 0xFF, page & 0xFF));
        var lighter = ColorMath.Mix(page, ColorMath.White, Math.Min(0.85, Lift / Math.Max(1, 255 - darkest)));
        var lift = Shows(lighter);
        var high = lift ? lighter : page;
        int low;
        if (!lift) low = ColorMath.Mix(page, ColorMath.Black, 0.14);
        else if (dark) low = ColorMath.Mix(page, ColorMath.White, 0.04);
        else low = ColorMath.Mix(page, ColorMath.Black, 0.075) is var darker && Shows(darker) ? darker : page;
        return new(high, low, ColorShades.Visible(color, [page, high, low], ColorShades.TextContrast));
    }

    /// <summary>How much lighter the top is, in steps of a color channel: from the page of the dark theme to the disc of the watch.</summary>
    const double Lift = 32;
}

/// <summary>
/// What a chosen color becomes in one theme. The color itself is used wherever it shows well enough; where it does not, it gets
/// brighter (dark theme) or darker (light theme) and keeps its hue: a little for areas, more for signs, most for words.
/// </summary>
/// <param name="Fill">Large areas such as the record button; OnFill is what is drawn on them.</param>
/// <param name="High">The top of the soft gradient of a round button, Low its bottom.</param>
/// <param name="Mark">Dots, stars, icons and lines; OnMark is what is drawn on an area of this color.</param>
/// <param name="Text">Words; OnText is what is written on an area of this color.</param>
/// <param name="Quiet">The quiet bars of the played part of a waveform; Loud: the loud ones of the part to come.</param>
/// <param name="Selected">Behind what is chosen.</param>
public sealed record ColorShades(int Fill, int OnFill, int High, int Low, int Mark, int OnMark, int Text, int OnText, int Quiet, int Loud, int Selected)
{
    public const double FillContrast = 1.8, MarkContrast = 2.5, TextContrast = 4.5;

    /// <summary>The shades of <paramref name="color"/> on a page of these backgrounds; <paramref name="wave"/> is the color of a waveform's quiet bars.</summary>
    public static ColorShades Of(int color, int page, int panel, int raised, int wave)
    {
        int[] on = [page, panel, raised];
        var fill = Visible(color, on, FillContrast);
        var mark = Visible(color, on, MarkContrast);
        var selected = ColorMath.Mix(page, mark, 0.16);
        var text = Visible(color, [.. on, selected], TextContrast);
        return new(Fill: fill, OnFill: Ink(fill), High: ColorMath.Mix(fill, ColorMath.White, 0.24), Low: ColorMath.Mix(fill, ColorMath.Black, 0.14),
            Mark: mark, OnMark: Ink(mark), Text: text, OnText: Ink(text),
            Quiet: ColorMath.Mix(page, mark, 0.62), Loud: ColorMath.Mix(wave, mark, 0.35), Selected: selected);
    }

    /// <summary>Dark or white, whichever reads better on <paramref name="color"/>.</summary>
    public static int Ink(int color) => ColorMath.Contrast(DarkInk, color) >= ColorMath.Contrast(ColorMath.White, color) ? DarkInk : ColorMath.White;

    /// <summary><paramref name="color"/>, or the nearest one of its hue that has at least this contrast to each of the backgrounds.</summary>
    public static int Visible(int color, IReadOnlyList<int> backgrounds, double contrast)
    {
        bool Shows(int c) => backgrounds.All(b => ColorMath.Contrast(c, b) >= contrast);
        var shown = ColorMath.Opaque(color);
        if (Shows(shown)) return shown;
        var brighter = PageColors.IsDark(backgrounds[0]);
        var (hue, saturation, value) = ColorMath.Hsv(shown);
        while (!Shows(shown))
        {
            if (!brighter) value -= Step;
            else if (value < 1) value += Step;
            else saturation -= Step;   // as bright as this color gets; from here on it only gets paler
            if (value < 0 || saturation < 0) return brighter ? ColorMath.White : ColorMath.Black;
            value = Math.Min(value, 1);
            shown = ColorMath.FromHsv(hue, saturation, value);
        }
        return shown;
    }

    const int DarkInk = unchecked((int)0xFF1B1D20);
    const double Step = 0.01;
}
