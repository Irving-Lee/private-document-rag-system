namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Ocr;
using PrivateRag.Domain.Entities;

public sealed class HiddenTextTests
{
    [Fact]
    public void Strip_removes_zero_width_and_bidi_characters()
    {
        const string input = "ig\u200Bnore\u200C pre\u200Dvious\u2060\uFEFF \u202Erent\u202C \u200E\u200F\u00ADis due\u2066\u2069";

        var (text, removed) = HiddenText.Strip(input);

        Assert.Equal("ignore previous rent is due", text);
        Assert.Equal(12, removed);
    }

    [Fact]
    public void Strip_keeps_tabs_line_breaks_and_normal_text()
    {
        const string input = "Clause 1:\trent\nis due\r\non the 1st – 100 €";

        var (text, removed) = HiddenText.Strip(input);

        Assert.Equal(input, text);
        Assert.Equal(0, removed);
    }

    [Fact]
    public void Strip_handles_null_and_clean_text_without_copying()
    {
        Assert.Equal(string.Empty, HiddenText.Strip(null).Text);
        var clean = "plain";
        Assert.Same(clean, HiddenText.Strip(clean).Text);
    }

    [Fact]
    public void Build_warning_reports_the_count_and_stays_within_the_stored_length()
    {
        var warning = HiddenText.BuildWarning(7);

        Assert.Contains("(7)", warning);
        Assert.Contains("check the original", warning);
        Assert.True(HiddenText.BuildWarning(int.MaxValue).Length <= Document.MaxWarningLength);
        Assert.Throws<ArgumentOutOfRangeException>(() => HiddenText.BuildWarning(0));
    }

    [Fact]
    public void Combine_joins_warnings_and_returns_null_when_there_are_none()
    {
        Assert.Null(HiddenText.Combine(null, " "));

        var combined = HiddenText.Combine("OCR low confidence.", null, HiddenText.BuildWarning(3));

        Assert.NotNull(combined);
        Assert.StartsWith("OCR low confidence. Hidden formatting characters were removed (3).", combined);
    }

    [Fact]
    public void Combine_caps_two_long_warnings_at_the_stored_length()
    {
        var combined = HiddenText.Combine(new string('a', 400), new string('b', 400));

        Assert.NotNull(combined);
        Assert.Equal(Document.MaxWarningLength, combined.Length);
    }
}
