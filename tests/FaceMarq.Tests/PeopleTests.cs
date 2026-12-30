using FaceMarq.People;
using FaceMarq.Platform;

namespace FaceMarq.Tests;

/// <summary>How numbers, dates and weekly offs are read from forms and Excel files. All values are made up.</summary>
public class PeopleTests
{
    /// <summary>Exactly one last digit fits, whatever the eleven before it are.</summary>
    [Theory]
    [InlineData("22334455667")]
    [InlineData("90000000000")]
    [InlineData("45671239876")]
    public void Aadhaar_has_one_check_digit(string start) => Assert.Single("0123456789", d => Clean.Verhoeff(start + d));

    [Fact]
    public void Aadhaar_finds_every_single_wrong_digit()
    {
        var good = "22334455667" + "0123456789".Single(d => Clean.Verhoeff("22334455667" + d));
        Assert.Equal(good, Clean.Aadhaar($"{good[..4]} {good[4..8]}-{good[8..]}"));
        for (var i = 0; i < 12; i++)
            foreach (var d in "0123456789".Where(d => d != good[i]))
                Assert.Throws<Problem>(() => Clean.Aadhaar(good[..i] + d + good[(i + 1)..]));
    }

    [Theory]
    [InlineData("Sunday, 2nd and 4th Saturday", "7;2:6;4:6")]
    [InlineData("Sun", "7")]
    [InlineData("every Sunday off, last Friday", "7;L:5")]
    [InlineData("7;2:6", "7;2:6")]
    [InlineData("None", "")]
    [InlineData("Someday", null)]
    [InlineData("2nd", null)]
    public void Weekly_offs_are_read_from_words(string text, string? expected) => Assert.Equal(expected, Words.ReadRest(text));

    [Theory]
    [InlineData("7;2:6;4:6")]
    [InlineData("1;L:5")]
    [InlineData("")]
    public void Weekly_offs_survive_an_export(string rest) => Assert.Equal(rest, Words.ReadRest(Words.Rest(rest)));

    [Theory]
    [InlineData("27/12/2026", 27, 12)]
    [InlineData("03-04-2026", 3, 4)]
    [InlineData("2026-04-03", 3, 4)]
    [InlineData("3 Apr 2026", 3, 4)]
    public void Dates_are_read_the_Indian_way(string text, int day, int month) => Assert.Equal(new DateOnly(2026, month, day), Words.Date(text));

    [Fact]
    public void Wrong_dates_are_refused() => Assert.Null(Words.Date("12/27/2026"));
}
