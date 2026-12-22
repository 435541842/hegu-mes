using Hegu.MES.Contracts;
using Hegu.MES.Infrastructure;
using Hegu.MES.SharedKernel;
using System.Security.Cryptography;

namespace Hegu.MES.IntegrationTests;

public sealed class InspectionPhotoTests
{
    private static byte[] Sample(string name = "inspection") =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".jpg"));

    [Theory]
    [InlineData("inspection")]
    [InlineData("progressive")]
    public async Task MetadataMatchesUnmodifiedInput(string name)
    {
        var file = Sample(name);
        var digest = Convert.ToHexStringLower(SHA256.HashData(file));
        var data = await InspectionPhoto.Verify(file);
        Assert.Equal(128, data.Int("width"));
        Assert.Equal(96, data.Int("height"));
        Assert.Equal(digest, data.Str("sha256"));
        Assert.Equal(file.Length, data.Int("bytes"));
    }

    [Fact]
    public async Task PartialScansAndConcatenatedImagesFailClosed()
    {
        var file = Sample();
        await Assert.ThrowsAsync<Rule>(() => InspectionPhoto.Verify([..file[..^32], 255, 217]));
        await Assert.ThrowsAsync<Rule>(() => InspectionPhoto.Verify([..file, ..file]));
        await Assert.ThrowsAsync<Rule>(() => InspectionPhoto.Verify(file[..^1]));
    }

    [Fact]
    public async Task InvalidDimensionsAndOversizeAreRejected()
    {
        var file = Sample();
        var index = file.AsSpan().IndexOf(new byte[] {255,192});
        Assert.True(index > 0);
        file[index+5] = 0x7f;
        await Assert.ThrowsAsync<Rule>(() => InspectionPhoto.Verify(file));
        Assert.Throws<Rule>(() => InspectionPhoto.Parse(new string('A',3_000_001)));
        Assert.Throws<Rule>(() => InspectionPhoto.Parse("bad-data"));
    }
}
