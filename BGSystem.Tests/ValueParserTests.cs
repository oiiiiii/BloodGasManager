using BGShared.Utils;
using Xunit;

namespace BGSystem.Tests;

public class ValueParserTests
{
    [Theory]
    [InlineData("7.35-7.45", 7.35, 7.45)]
    [InlineData("36--37", 36, 37)]
    [InlineData("-3--3", -3, 3)]
    [InlineData("-3~-3", -3, -3)]
    [InlineData("-10 to 5", -10, 5)]
    public void ParseRange_HandlesPositiveNegativeAndDoubleDash(string text, double expectedMin, double expectedMax)
    {
        var (min, max) = ValueParser.ParseRange(text);

        Assert.Equal(expectedMin, min);
        Assert.Equal(expectedMax, max);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("N/A")]
    public void ParseRange_InvalidText_ReturnsNulls(string text)
    {
        var (min, max) = ValueParser.ParseRange(text);

        Assert.Null(min);
        Assert.Null(max);
    }
}
