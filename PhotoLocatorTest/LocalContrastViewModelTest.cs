using PhotoLocator.BitmapOperations;
using PhotoLocator.PictureFileFormats;
using System.Windows.Media.Imaging;

namespace PhotoLocator;

[TestClass]
public class LocalContrastViewModelTest
{
    public TestContext TestContext { get; set; }

    private static void SetupValues(LocalContrastViewModel vm1)
    {
        vm1.AstroStretch = 1;
        vm1.BackgroundRemovalSmooth = 1;
        vm1.ToneMapping = 1.1;
        vm1.DetailHandling = 1.2;
        vm1.MaxStretch = 70;
        vm1.Contrast = 1.1;
        vm1.ToneAdjustments[0].AdjustHue = 0.1f;
        vm1.ToneAdjustments[1].HueUniformity = 0.1f;
    }

    private static void CheckValues(LocalContrastViewModel vm1, LocalContrastViewModel vm2)
    {
        Assert.AreEqual(vm1.ToneMapping, vm2.ToneMapping);
        Assert.AreEqual(vm1.MaxStretch, vm2.MaxStretch);
        Assert.AreEqual(vm1.ToneAdjustments[0].AdjustHue, vm2.ToneAdjustments[0].AdjustHue);
        Assert.AreEqual(vm1.ToneAdjustments[1].HueUniformity, vm2.ToneAdjustments[1].HueUniformity);
        Assert.AreEqual(0, vm2.ActiveToneIndex);
    }

    [TestMethod]
    public void CopyAndPasteAdjustments_ShouldPreserveValues()
    {
        var vm1 = new LocalContrastViewModel();
        SetupValues(vm1);
        vm1.CopyAdjustmentsCommand.Execute(null);

        var vm2 = new LocalContrastViewModel();
        vm2.PasteAdjustmentsCommand.Execute(null);

        CheckValues(vm1, vm2);
    }

    [TestMethod]
    public void SaveAndRestoreAdjustments_ShouldPreserveValues()
    {
        var vm1 = new LocalContrastViewModel();
        SetupValues(vm1);
        vm1.SaveAdjustmentsCommand.Execute("test.pla");

        var vm2 = new LocalContrastViewModel();
        vm2.LoadAdjustmentsCommand.Execute("test.pla");

        CheckValues(vm1, vm2);
    }

    [TestMethod]
    public void ApplyOperations_ShouldProcessImage()
    {
        var vm = new LocalContrastViewModel();
        SetupValues(vm);
        using var stream = File.OpenRead(@"TestData\2022-06-17_19.03.02.jpg");
        vm.SourceBitmap = GeneralFileFormatHandler.LoadFromStream(stream, Rotation.Rotate0, int.MaxValue, true, TestContext.CancellationToken);

        var processedBitmap = vm.ApplyOperations(vm.SourceBitmap);

        var processedImage = new FloatBitmap(processedBitmap, 1);
        //processedImage.SaveToFile(@"Processed.png");

        Assert.AreEqual(0.3880304908508081, processedImage.Mean(), 1e-6);
    }

    [TestMethod]
    public void ApplyOperations_InAstroMode_ShouldProcessImage()
    {
        var vm = new LocalContrastViewModel();
        vm.IsAstroModeEnabled = true;
        SetupValues(vm);
        using var stream = File.OpenRead(@"TestData\2022-06-17_19.03.02.jpg");
        vm.SourceBitmap = GeneralFileFormatHandler.LoadFromStream(stream, Rotation.Rotate0, int.MaxValue, true, TestContext.CancellationToken);

        var processedBitmap = vm.ApplyOperations(vm.SourceBitmap);

        var processedImage = new FloatBitmap(processedBitmap, 1);
        //processedImage.SaveToFile(@"ProcessedAstro.png");

        Assert.AreEqual(0.25677898996399673, processedImage.Mean(), 1e-6);
    }
}
