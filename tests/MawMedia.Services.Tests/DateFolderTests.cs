namespace MawMedia.Services.Tests;

public class DateFolderTests
{
    [Theory]
    [InlineData("2026-12-31T23:59:59.999Z", "2026/2026-12-31")]
    [InlineData("2027-01-01T00:00:00Z", "2027/2027-01-01")]
    // by utc, whatever the time where it was sent from
    [InlineData("2027-03-04T21:30:00-05:00", "2027/2027-03-05")]
    public void IsTheDayTheIdWasMade(string made, string folder) =>
        Assert.Equal(folder, DateFolder.For(Guid.CreateVersion7(DateTimeOffset.Parse(made, System.Globalization.CultureInfo.InvariantCulture))));

    // of an upload made on 2026-12-31 at 22:02 utc
    [Fact]
    public void ReadsAnIdThatIsThere() =>
        Assert.Equal("2026/2026-12-31", DateFolder.For(Guid.Parse("01a2ce20-1e7b-726d-a6e2-6071bf92a518")));

    [Fact]
    public void RefusesAnIdWithoutADay() =>
        Assert.Throws<ArgumentException>(() => DateFolder.For(Guid.NewGuid()));
}
