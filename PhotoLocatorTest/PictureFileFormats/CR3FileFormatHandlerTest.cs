using OpenCvSharp;
using System.Windows.Media.Imaging;

namespace PhotoLocator.PictureFileFormats;

[TestClass]
public class CR3FileFormatHandlerTest
{
    [TestMethod]
    public void LoadFromStream_ShouldLoadTestCr3()
    {
        const string FileName = @"TestData\test.cr3";

        if (!File.Exists(FileName))
            Assert.Inconclusive("CR3 image not found");

        using var stream = File.OpenRead(FileName);
        var image = CR3FileFormatHandler.LoadFromStream(stream, Rotation.Rotate0, 320, true, default);

        Assert.AreEqual(320, image.PixelWidth);
        Assert.IsGreaterThan(0, image.PixelHeight);
    }
}