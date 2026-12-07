using Jotter.Core;
using Xunit;

public class AudioTimeTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(9.4, "0:09")]
    [InlineData(65, "1:05")]
    [InlineData(725, "12:05")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Formats_times(double seconds, string expected) => Assert.Equal(expected, AudioTime.Format(TimeSpan.FromSeconds(seconds)));

    [Fact] public void Fraction_is_clamped_and_safe_without_length()
    {
        Assert.Equal(0.5, AudioTime.Fraction(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)));
        Assert.Equal(1, AudioTime.Fraction(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(10)));
        Assert.Equal(0, AudioTime.Fraction(TimeSpan.FromSeconds(5), TimeSpan.Zero));
    }

    [Fact] public void Click_position_maps_to_time_within_the_bar()
    {
        var total = TimeSpan.FromSeconds(10);
        Assert.Equal(TimeSpan.FromSeconds(2.5), AudioTime.FromBar(50, 200, total));
        Assert.Equal(TimeSpan.Zero, AudioTime.FromBar(-20, 200, total));
        Assert.Equal(total, AudioTime.FromBar(999, 200, total));
        Assert.Equal(TimeSpan.Zero, AudioTime.FromBar(10, 0, total));
    }
}
