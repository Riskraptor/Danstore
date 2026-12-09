using System.Text.Json;
using DanStore.Core.Store;

namespace DanStore.Tests;

public class StoreDateTests
{
    [Theory]
    [InlineData("2026-11-24T00:00:00.0000000Z", "2026-11-24")]
    [InlineData("9998-12-30T00:00:00.0000000Z", null)] // the Store's "no date"
    [InlineData("1753-01-01T00:00:00Z", null)]
    [InlineData("not a date", null)]
    public void A_placeholder_date_is_no_date(string text, string? expected)
    {
        using var doc = JsonDocument.Parse($$"""{"ReleaseDateUtc":"{{text}}"}""");
        Assert.Equal(expected, doc.RootElement.Date("ReleaseDateUtc")?.ToString("yyyy-MM-dd"));
    }
}
