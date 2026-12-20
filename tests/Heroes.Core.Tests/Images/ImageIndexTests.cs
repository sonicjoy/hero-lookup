using Heroes.Core.Api;
using Heroes.Core.Images;

namespace Heroes.Core.Tests.Images;

public class ImageIndexTests
{
    [Fact]
    public void R2_2_KnownFile_IsEscaped() =>
        Assert.Equal(ImageIndex.BaseUrl + "114-bling!.jpg".Replace("!", Uri.EscapeDataString("!")), ImageIndex.UrlFor(114));

    [Fact]
    public void R2_2_ABomb() => Assert.Equal(ImageIndex.BaseUrl + "1-a-bomb.jpg", ImageIndex.UrlFor(1));

    [Fact]
    public void R2_2_IdWithNoFile_IsNull() => Assert.Null(ImageIndex.UrlFor(113));

    [Fact]
    public void R2_2_EveryUrl_IsUnderTheLgFolder_AndMatchesItsId() =>
        Assert.All(RecordedFixtures.HeroesById().Keys, id =>
        {
            if (ImageIndex.FileFor(id) is { } file)
            {
                Assert.StartsWith($"{id}-", file);
                Assert.StartsWith(ImageIndex.BaseUrl, ImageIndex.UrlFor(id));
            }
        });
}
