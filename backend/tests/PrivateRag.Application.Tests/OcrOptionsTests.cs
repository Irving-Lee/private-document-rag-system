namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Ocr;
using PrivateRag.Domain.Enums;

public sealed class OcrOptionsTests
{
    [Fact]
    public void Defaults_AreValid()
    {
        var options = new OcrOptions();
        options.Validate();

        Assert.True(options.Enabled);
        Assert.Equal("tesseract", options.ExecutablePath);
        Assert.Equal(200, options.RenderDpi);
        Assert.Equal(60, options.LowConfidenceThreshold);
    }

    [Theory]
    [InlineData("ExecutablePath")]
    [InlineData("Languages")]
    [InlineData("RenderDpi")]
    [InlineData("MinTextCharacters")]
    [InlineData("TimeoutSecondsPerPage")]
    [InlineData("MaxPages")]
    [InlineData("LowConfidenceThreshold")]
    [InlineData("PageSegmentationMode")]
    [InlineData("TableCellGapRatio")]
    [InlineData("MaxTableColumns")]
    [InlineData("MaxTableRows")]
    public void Validate_RejectsOutOfRangeValues(string property)
    {
        var options = new OcrOptions();

        object invalid = property switch
        {
            "ExecutablePath" or "Languages" => " ",
            "RenderDpi" => 50,
            "MinTextCharacters" => -1,
            "TimeoutSecondsPerPage" => 0,
            "MaxPages" => 0,
            "LowConfidenceThreshold" => 101.0,
            "PageSegmentationMode" => 14,
            "TableCellGapRatio" => 0.5,
            "MaxTableColumns" => 1,
            _ => 0,
        };
        typeof(OcrOptions).GetProperty(property)!.SetValue(options, invalid);

        Assert.Throws<InvalidOperationException>(options.Validate);
    }
}

public sealed class OcrWarningTests
{
    private static ExtractedPage Page(int number, ExtractionMethod method, double? confidence) =>
        new(number, "text", method, confidence);

    [Fact]
    public void Build_LowConfidenceOcrPage_ReturnsWarningWithLowestConfidence()
    {
        var warning = OcrWarning.Build([Page(1, ExtractionMethod.Ocr, 72), Page(2, ExtractionMethod.Ocr, 38.4)], 60);

        Assert.NotNull(warning);
        Assert.Contains("lowest 38 %", warning);
        Assert.Contains("Check the original", warning);
        Assert.True(warning.Length <= OcrOptions.MaxWarningLength);
    }

    [Fact]
    public void Build_OnlyTextPagesOrHighConfidence_ReturnsNull()
    {
        Assert.Null(OcrWarning.Build([Page(1, ExtractionMethod.Text, null)], 60));
        Assert.Null(OcrWarning.Build([Page(1, ExtractionMethod.Ocr, 60), Page(2, ExtractionMethod.Ocr, 95)], 60));
        Assert.Null(OcrWarning.Build([], 60));
    }
}
