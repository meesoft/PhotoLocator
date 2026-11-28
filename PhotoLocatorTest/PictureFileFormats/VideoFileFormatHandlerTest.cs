using PhotoLocator.Helpers;
using PhotoLocator.Settings;

namespace PhotoLocator.PictureFileFormats;

[TestClass]
public class VideoFileFormatHandlerTest
{
    [TestMethod]
    public void LoadFromFile_ShouldLoadTestVideo()
    {
        if (!File.Exists(VideoProcessingTest.FFmpegPath))
            Assert.Inconclusive("FFmpeg not found in " + Path.GetFullPath(VideoProcessingTest.FFmpegPath));

        var settings = new ObservableSettings { FFmpegPath = VideoProcessingTest.FFmpegPath };
        var (image, timestamp, location, metadata) = VideoFileFormatHandler.LoadFromFile(
            VideoProcessingTest.SourceVideoPath, int.MaxValue, null, settings, default);

        Assert.AreEqual(320, image.PixelWidth);
        Assert.AreEqual(180, image.PixelHeight);
        Assert.IsNull(timestamp);
        Assert.IsNotNull(location);
        Assert.AreEqual(55.3737, location.Latitude, 0.0001);
        Assert.AreEqual(11.1673, location.Longitude, 0.0001);
        Assert.IsNotNull(metadata);
        Assert.IsTrue(metadata.StartsWith("00:00:00.50,", StringComparison.Ordinal));
    }
}