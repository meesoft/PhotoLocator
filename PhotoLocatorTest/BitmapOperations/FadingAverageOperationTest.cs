using System.Windows.Media.Imaging;

namespace PhotoLocator.BitmapOperations;

[TestClass]
public sealed class FadingAverageOperationTest
{
    [TestMethod]
    [DataRow(0f, 1f)]
    [DataRow(0.25f, 0.75f)]
    public void GetResult8_TwoFrames_ShouldReturnMean(float firstImageValue, float secondImageValue)
    {
        var firstImage = CreateFrame(6, 4, firstImageValue);
        var secondImage = CreateFrame(6, 4, secondImageValue);

        using var operation = new FadingAverageOperation(2, null, null, default);
        operation.ProcessImage(firstImage);
        operation.ProcessImage(secondImage);

        Assert.IsTrue(operation.IsResultReady);
        Assert.AreEqual(2, operation.ProcessedImages);

        var result = new FloatBitmap(operation.GetResult8(), 1);
        Assert.AreEqual((firstImageValue + secondImageValue * 2) / 3f, result.Mean(), 0.01);
    }

    [TestMethod]
    public void GetResult8_ThreeFrames_ShouldScaleByProcessedImageCount()
    {
        using var operation = new FadingAverageOperation(2, null, null, default);
        operation.ProcessImage(CreateFrame(6, 4, 0f));
        operation.ProcessImage(CreateFrame(6, 4, 1f));
        operation.ProcessImage(CreateFrame(6, 4, 1f));

        var result = new FloatBitmap(operation.GetResult8(), 1);
        Assert.AreEqual(1, result.Mean(), 0.01);
        Assert.AreEqual(3, operation.ProcessedImages);
    }

    private static BitmapSource CreateFrame(int width, int height, float value)
    {
        var image = new FloatBitmap(width, height, 3);
        image.ProcessElementWise(_ => value);
        return image.ToBitmapSource(96, 96, 1);
    }
}
