namespace PhotoLocator.PictureFileFormats;

[TestClass]
public class GeneralFileFormatHandlerTest
{
    [TestMethod]
    public void GetLowerExtension_SholdHandleRelativePath()
    {
        Assert.AreEqual(".jpg", GeneralFileFormatHandler.GetLowerExtension(@".\dir\Test.JPG"));
    }

    [TestMethod]
    public void GetLowerExtension_ShouldHandleUpperCaseExtension()
    {
        Assert.AreEqual(".jpeg", GeneralFileFormatHandler.GetLowerExtension(".JPEG"));
    }
}
