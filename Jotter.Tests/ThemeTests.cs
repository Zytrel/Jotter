using Jotter.Core;

/// <summary>The setting "Theme" and what a theme in colors gives each part of the window. What both apps share is in <see cref="SharedColorsTests"/>.</summary>
public class ThemeTests
{
    static int C(string code) => ColorMath.Parse(code)!.Value;
    static readonly AppColors Own = AppColors.Stored("#8FC7FF", "#FFC46B", "#F1E6CF");
    static readonly string[] InColors = [AppTheme.Ink, AppTheme.Aurora, AppTheme.Sunset, AppTheme.Sage];

    [Fact] public void A_saved_theme_stays_and_an_unknown_one_is_dark()
    {
        foreach (var theme in AppTheme.All) Assert.Equal(theme, AppTheme.Stored(theme));
        Assert.Equal(AppTheme.Dark, AppTheme.Stored("sepia"));
        Assert.Equal(AppTheme.Dark, AppTheme.Stored(null));
        Assert.Equal(AppTheme.Dark, new Settings().Theme);
    }

    [Fact] public void Only_System_looks_at_Windows_and_Custom_at_its_background()
    {
        foreach (var systemDark in new[] { true, false })
        {
            Assert.Equal(systemDark, AppTheme.IsDark(AppTheme.System, systemDark, Own));
            Assert.Equal([true, true, true, false], InColors.Select(t => AppTheme.IsDark(t, systemDark, Own)));
            Assert.True(AppTheme.IsDark(AppTheme.Dark, systemDark, Own));
            Assert.False(AppTheme.IsDark(AppTheme.Light, systemDark, Own));
            Assert.False(AppTheme.IsDark(AppTheme.Custom, systemDark, Own));
            Assert.True(AppTheme.IsDark(AppTheme.Custom, systemDark, Own with { Background = C("#1C2A44") }));
        }
    }

    /// <summary>The button with the sun and the moon: a theme in colors is not lost by it.</summary>
    [Fact] public void The_button_in_the_header_leads_back_to_a_theme_in_colors()
    {
        (string, string) Click(string theme, string left = "", bool systemDark = true) => AppTheme.Switched(theme, left, systemDark, Own);
        Assert.Equal(("light", ""), Click("dark"));
        Assert.Equal(("dark", ""), Click("light"));
        Assert.Equal(("light", ""), Click("system"));
        Assert.Equal(("dark", ""), Click("system", systemDark: false));
        Assert.Equal(("light", "ink"), Click("ink"));
        Assert.Equal(("ink", ""), Click("light", "ink"));
        Assert.Equal(("dark", "sage"), Click("sage"));
        Assert.Equal(("sage", ""), Click("dark", "sage"));
        Assert.Equal(("dark", "custom"), Click("custom"));
        Assert.Equal(("custom", ""), Click("dark", "custom"));
        Assert.Equal(("light", ""), Click("dark", "ink"));       // as dark as the one that is on: would change nothing for the eyes
        Assert.Equal(("dark", ""), Click("light", "sepia"));
    }

    [Fact] public void The_colors_are_kept_in_the_settings()
    {
        var s = new Settings();
        Assert.Equal(new AppColors(), s.Colors);
        s.Colors = Own;
        s = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.Equal(("#8FC7FF", "#FFC46B", "#F1E6CF"), (s.PrimaryColor, s.SecondaryColor, s.BackgroundColor));
        Assert.Equal(Own, s.Colors);
        s.BackgroundColor = "nonsense";
        Assert.Null(s.Colors.Background);
    }

    [Fact] public void The_gold_on_graphite_or_the_light_page_changes_nothing()
    {
        foreach (var page in new[] { AppColors.Graphite, AppColors.LightPage })
        {
            var roles = ThemeRoles.Of(new AppColors(Background: page), modern: true);
            Assert.Empty(roles.Solid);
            Assert.Empty(roles.Gradients);
        }
        // Another primary color alone leaves the page and what only shows something as they are.
        var blue = ThemeRoles.Of(new AppColors(Primary: C("#7CA8FF"), Background: AppColors.Graphite), modern: false).Solid;
        Assert.Contains("Primary", blue.Keys);
        Assert.DoesNotContain("Secondary", blue.Keys);
        Assert.DoesNotContain("Bg", blue.Keys);
    }

    public static IEnumerable<object[]> Looks => [[true], [false]];

    [Theory, MemberData(nameof(Looks))]
    public void Everything_can_be_read_in_every_theme_and_on_every_background(bool modern)
    {
        var backgrounds = new[] { "#F1E6CF", "#D9A441", "#FFFFFF", "#1C2A44", "#4E1C28", "#1F3A2E" }.Select(C)
            .Concat(Enumerable.Range(0, 32).Select(i => ColorMath.Opaque(i * 8 * 0x10101)))
            .Concat(Enumerable.Range(0, 120).Select(i => ColorMath.Opaque(i * 0x022A7D)));
        var colors = new[] { "#1C2A44", "#D9A441", "#FF0000" }.Select(C);
        var all = InColors.Select(t => AppTheme.Colors(t, Own)!)
            .Concat(from b in backgrounds from c in colors select new AppColors(c, AppColors.Gold, b));
        foreach (var own in all)
        {
            var r = ThemeRoles.Of(own, modern).Solid;
            if (!r.ContainsKey("Bg")) continue;
            void Reads(string words, double least, params string[] areas)
            {
                foreach (var area in areas)
                    Assert.True(ColorMath.Contrast(r[words], r[area]) >= least, $"{words} {ColorMath.Hex(r[words])} on {area} {ColorMath.Hex(r[area])} of {own}");
            }
            string[] everywhere = ["Bg", "Panel", "Field", "ListBack", "BarBack", "SearchBack", "PlayerBack"];
            Reads("Text", 4.5, [.. everywhere, "Hover"]);
            Reads("Muted", 4.5, everywhere);
            Reads("Muted", 4, "Hover");
            Reads("PrimaryText", 4.5, everywhere);
            Reads("SecondaryText", 4.5, everywhere);
            Reads("Danger", 4.5, everywhere);
            Reads("GroupText", 4.5, "ListBack");
            Reads("SpeedText", 4.5, "PlayerBack");
            Reads("Primary", 2.5, everywhere);
            Reads("Secondary", 2.5, everywhere);
            Reads("StatusOn", 2.5, everywhere);
            Reads("PrimaryFill", 1.8, everywhere);
            Reads("OnPrimary", 4, "Primary");
            Reads("OnPrimaryFill", 4, "PrimaryFill");
            Reads("OnSecondary", 4, "Secondary");
        }
    }
}
