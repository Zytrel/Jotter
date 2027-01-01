using System.Text.Json.Nodes;
using Jotter.Core;
using static SharedCases;

/// <summary>The themes in colors, from testdata/shared/colors.json (the Android tests run the same file).</summary>
public class SharedColorsTests
{
    public static TheoryData<string, int, string> Cases => Of("colors.json", "ready", "shades", "start", "picked");

    [Theory, MemberData(nameof(Cases))]
    public void Colors_rules(string section, int index, string label)
    {
        _ = label;
        var c = Case("colors.json", section, index);
        switch (section)
        {
            case "ready": Assert.Equal(Colors(c["expect"]), AppTheme.Colors(Str(c["name"])!, new AppColors())); break;
            case "start": Assert.Equal(Colors(c["expect"]), AppTheme.CustomStart(Str(c["name"])!, Colors(c["own"]), c["systemDark"]!.GetValue<bool>())); break;
            case "picked": Assert.Equal(c["expect"]!.GetValue<bool>(), AppTheme.Picked(Colors(c["own"]))); break;
            default:
                var own = Colors(c["colors"]);
                var expect = c["expect"]!;
                var p = PageColors.Of(own.Page);
                Assert.Equal(expect["dark"]!.GetValue<bool>(), PageColors.IsDark(own.Page));
                Assert.Equal(Strings(expect["page"]), Hex(p.Page, p.Panel, p.Raised, p.Tonal, p.Line, p.Ink, p.Muted, p.Danger, p.Wave));
                Assert.Equal(Strings(expect["primary"]), Shades(own.Primary, p));
                Assert.Equal(Strings(expect["secondary"]), Shades(own.Secondary, p));
                var side = SideColors.Of(p.Page, own.Primary);
                Assert.Equal(Strings(expect["side"]), Hex(side.High, side.Low, side.Sign));
                break;
        }
    }

    static List<string> Shades(int color, PageColors p)
    {
        var s = ColorShades.Of(color, p.Page, p.Panel, p.Raised, p.Wave);
        return Hex(s.Fill, s.OnFill, s.High, s.Low, s.Mark, s.OnMark, s.Text, s.OnText, s.Quiet, s.Loud, s.Selected);
    }

    static List<string> Hex(params int[] colors) => colors.Select(ColorMath.Hex).ToList();
    static AppColors Colors(JsonNode? n) => AppColors.Stored(Str(n![0]), Str(n[1]), Str(n[2]));
}
