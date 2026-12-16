using Vision.Desktop.Sources;
using Vision.Desktop.ViewModels;
using Vision.Desktop.VirtualCam;

namespace Vision.Desktop.Tests;

public class DefaultCameraTests
{
    private static VideoSourceItem Camera(string name) => new("id-" + name, name, isPhone: false);

    [Fact]
    public void BuiltInCamera_IsTheDefault_NotThePhoneInput()
    {
        var items = new[] { VideoSourceItem.Phone, Camera("Built-in Webcam") };
        Assert.Equal("Built-in Webcam", SourcesViewModel.PickDefaultCamera(items)!.Name);
    }

    [Fact]
    public void PhoneLinkedVirtualCamera_IsSkipped_WhenARealCameraExists()
    {
        var items = new[]
        {
            VideoSourceItem.Phone,
            Camera("Example Phone (Windows Virtual Camera)"),
            Camera("Integrated Camera"),
        };
        Assert.Equal("Integrated Camera", SourcesViewModel.PickDefaultCamera(items)!.Name);
    }

    [Fact]
    public void VirtualCamera_IsStillUsed_WhenItIsTheOnlyOne() =>
        Assert.Equal("Phone Link (Virtual Camera)",
            SourcesViewModel.PickDefaultCamera([VideoSourceItem.Phone, Camera("Phone Link (Virtual Camera)")])!.Name);

    [Fact]
    public void NoCamera_FallsBackToNull_SoThePhoneInputIsUsed() =>
        Assert.Null(SourcesViewModel.PickDefaultCamera([VideoSourceItem.Phone]));

    [Fact]
    public void RememberedSource_IsIgnored_UnlessTheUserChoseIt()
    {
        // What upstream left behind on a machine: the phone-linked virtual camera, never picked on purpose here.
        var phoneLink = Camera("Example Phone (Windows Virtual Camera)");
        var items = new[] { VideoSourceItem.Phone, phoneLink, Camera("Built-in Webcam") };

        var chosen = SourcesViewModel.ChooseInitialSource(items, phoneLink.Id, lastSourceIsUserChoice: false);

        Assert.Equal("Built-in Webcam", chosen.Name);
    }

    [Fact]
    public void RememberedSource_IsRestored_WhenTheUserChoseIt()
    {
        var usb = Camera("USB Webcam");
        var items = new[] { VideoSourceItem.Phone, Camera("Built-in Webcam"), usb };

        Assert.Same(usb, SourcesViewModel.ChooseInitialSource(items, usb.Id, lastSourceIsUserChoice: true));
        Assert.Same(VideoSourceItem.Phone, SourcesViewModel.ChooseInitialSource(items, VideoSourceItem.PhoneId, lastSourceIsUserChoice: true));
    }

    [Fact]
    public void UserChoice_ThatIsGone_FallsBackToTheBuiltInCamera_NotThePhone()
    {
        var items = new[] { VideoSourceItem.Phone, Camera("Built-in Webcam") };

        Assert.Equal("Built-in Webcam",
            SourcesViewModel.ChooseInitialSource(items, "id-unplugged", lastSourceIsUserChoice: true).Name);
    }

    [Theory]
    [InlineData("DirectShow Softcam", true)]
    [InlineData("Corbie Virtual Camera", true)]
    [InlineData("corbie virtual camera", true)]
    [InlineData("Vision Virtual Camera", true)]   // the name the early 2.2.0 preview builds registered
    [InlineData("vision virtual camera", true)]
    [InlineData("Built-in Webcam", false)]
    [InlineData("Integrated Camera", false)]
    [InlineData("Example Phone (Windows Virtual Camera)", false)]
    public void OwnVirtualCamera_IsNeverOfferedAsInput(string name, bool isOwn) =>
        Assert.Equal(isOwn, SoftcamCamera.IsOwnDevice(name));
}

public class VirtualCameraNameTests
{
    [Fact]
    public void Texts_ShowTheRegisteredName_InsteadOfTheStockOne()
    {
        var text = "In Teams, Zoom or Discord, choose the “DirectShow Softcam” camera.";

        Assert.Equal(
            "In Teams, Zoom or Discord, choose the “Corbie Virtual Camera” camera.",
            Vision.Desktop.Localization.Loc.WithVirtualCameraName(text, "Corbie Virtual Camera"));
    }

    [Theory]
    [InlineData("DirectShow Softcam")]
    [InlineData("")]
    [InlineData("   ")]
    public void Texts_AreUntouched_WhileTheCameraKeepsItsStockName(string name)
    {
        var text = "choose the “DirectShow Softcam” camera";

        Assert.Equal(text, Vision.Desktop.Localization.Loc.WithVirtualCameraName(text, name));
    }
}
