using System.Diagnostics;

namespace PhotoLocator.BitmapOperations;

[TestClass]
public class AiDenoiseOperationTest
{
    [TestMethod]
    [DataRow(8, 1, 8, 2, "dncnn_test.onnx")]
    [DataRow(10, 1, 8, 0, "dncnn_test.onnx")]
    [DataRow(8, 3, 8, 2, "dncnn_test.onnx")]
    [DataRow(10, 3, 8, 0, "dncnn_test.onnx")]
    [DataRow(1440, 3, 768, 50, AiDenoiseOperation.DefaultModelFileName)]
    public void Apply_ShouldRunDenoiseModel_With3Planes(int imageSize, int planes, int tileSize, int tileOverlap, string modelName)
    {
        var modelPath = Path.Combine(AppContext.BaseDirectory, "TestData", modelName);
        if (!File.Exists(modelPath))
            Assert.Inconclusive($"Pretrained ONNX file not found: {modelPath}");

        var bitmap = new FloatBitmap(imageSize, imageSize, planes);
        if (planes == 1)
        {
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                    bitmap.Elements[y, x] = ((x * 13 + y * 7) % 17) / 16f;
        }
        else
        {
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    bitmap.Elements[y, x * 3 + 0] = ((x * 13 + y * 7) % 17) / 16f;
                    bitmap.Elements[y, x * 3 + 1] = (float)(0.5 + 0.2 * Math.Sin(x * 0.7 + y * 0.9));
                    bitmap.Elements[y, x * 3 + 2] = (float)(1.0 - 0.3 * Math.Cos(x * 0.5 + y * 0.4));
                }
        }

        var op = new AiDenoiseOperation
        {
            SrcBitmap = bitmap,
            DstBitmap = new FloatBitmap(),
            ModelPath = modelPath,
            ExpectColorModel = true,
            TileSize = tileSize,
            TileOverlap = tileOverlap,
        };

        var sw = Stopwatch.StartNew();
        op.Apply();
        Debug.WriteLine($"Denoise operation completed in {sw.Elapsed.TotalSeconds:F1} s.");

        Assert.IsNotNull(op.DstBitmap);
        Assert.AreEqual(bitmap.Width, op.DstBitmap.Width);
        Assert.AreEqual(bitmap.Height, op.DstBitmap.Height);
        Assert.AreEqual(bitmap.PlaneCount, op.DstBitmap.PlaneCount);
        Assert.IsTrue(op.DstBitmap.Elements.Cast<float>().All(v => !float.IsNaN(v)), "Model output contains NaN values.");
        Assert.IsTrue(op.DstBitmap.Elements.Cast<float>().All(v => v is >= 0f and <= 1f), "Model output is outside the normalized [0,1] range.");
    }
}
