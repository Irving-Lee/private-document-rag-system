namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Chunks;

public sealed class PageMapTests
{
    [Fact]
    public void Create_JoinsPagesWithSeparator()
    {
        var map = PageMap.Create(["page one", "page two"]);

        Assert.Equal("page one\n\npage two", map.Text);
        Assert.Equal(2, map.PageCount);
    }

    [Fact]
    public void GetPageRange_RangeInsideOnePage_ReturnsThatPage()
    {
        var map = PageMap.Create(["0123456789", "abcdefghij"]);

        Assert.Equal((1, 1), map.GetPageRange(0, 5));
        Assert.Equal((2, 2), map.GetPageRange(14, 20));
    }

    [Fact]
    public void GetPageRange_RangeAcrossPages_ReturnsFullSpan()
    {
        var map = PageMap.Create(["0123456789", "abcdefghij"]);

        Assert.Equal((1, 2), map.GetPageRange(5, 15));
    }

    [Fact]
    public void GetPageRange_RangeInSeparatorOnly_AttributesToNextPage()
    {
        // Page 1 ends at 10, separator is 10..12, page 2 starts at 12.
        var map = PageMap.Create(["0123456789", "abcdefghij"]);

        Assert.Equal((2, 2), map.GetPageRange(10, 12));
    }

    [Fact]
    public void GetPageRange_LastCharacter_ReturnsLastPage()
    {
        var map = PageMap.Create(["a", "b", "c"]);

        Assert.Equal((3, 3), map.GetPageRange(map.Text.Length - 1, map.Text.Length));
    }

    [Fact]
    public void GetPageRange_InvalidRange_Throws()
    {
        var map = PageMap.Create(["abc"]);

        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetPageRange(2, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.GetPageRange(-1, 2));
    }
}
