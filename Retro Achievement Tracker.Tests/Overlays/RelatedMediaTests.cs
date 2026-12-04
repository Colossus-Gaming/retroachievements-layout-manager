using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Related Media overlay: one picture of the game, from RetroAchievements or from the LaunchBox folder.
    [TestFixture]
    public class RelatedMediaTests
    {
        private FakeRa ra;
        private string launchBox;
        private static RelatedMediaController C => RelatedMediaController.Instance;

        // A 1x1 PNG.
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            ra = new FakeRa();
            launchBox = Path.Combine(TestEnvironment.WorkDir, "LaunchBox");
            Directory.CreateDirectory(Path.Combine(launchBox, "Images", "Super Nintendo Entertainment System", "Box - Front"));
            File.WriteAllBytes(Path.Combine(launchBox, "Images", "Super Nintendo Entertainment System", "Box - Front", "Super Mario World-01.png"), Png);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown() => ra.Dispose();

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Overlay.CatchUiErrors();
            UiThread.Invoke(() =>
            {
                C.LaunchBoxFilePath = launchBox;
                // A game is loaded: MainWindow.UpdateLaunchBoxReferences set its RA pictures.
                C.RABadgeIconURI = RaImage("icon");
                C.RABoxArtURI = RaImage("box");
                C.RATitleScreenURI = RaImage("title");
                C.RAScreenshotURI = RaImage("ingame");
            });
        }

        [TearDown]
        public void TearDown()
        {
            string[] errors = Overlay.TakeUiErrors();
            Overlay.Close<RelatedMediaController>(() => C.IsOpen);
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        // Every test its own picture: the controller skips an image it already shows.
        private string RaImage(string kind) => ra.Url + "/Images/" + kind + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png";

        private static Form Open() => Overlay.Open<RelatedMediaController>(() => C.Show(), () => C.IsOpen);

        private static string ImageSource(Form window, string expected) => Overlay.Await(window, Js.Attribute("#image-asset", "src"), expected);

        public static IEnumerable<RelatedMediaSelection> Selections => Enum.GetValues(typeof(RelatedMediaSelection)).Cast<RelatedMediaSelection>().Where(x => x != RelatedMediaSelection.None);

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            // The *URI properties are the current game's pictures, not settings.
            string[] pictures = typeof(RelatedMediaController).GetProperties().Where(x => x.Name.EndsWith("URI")).Select(x => x.Name).ToArray();
            Assert.That(pictures, Has.Length.EqualTo(16));

            Assert.That(SettingsRoundTrip.Check(() => C, pictures), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.RelatedMediaSelection), Is.EqualTo(RelatedMediaSelection.RABadgeIcon));
            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
        }

        [TestCaseSource(nameof(Selections))]
        public void Selection_RoundTrips(RelatedMediaSelection selection)
        {
            UiThread.Invoke(() => C.RelatedMediaSelection = selection);

            Assert.That(UiThread.Invoke(() => C.RelatedMediaSelection), Is.EqualTo(selection));
        }

        [Test]
        public void Selection_None_KeepsThePreviousChoice()
        {
            UiThread.Invoke(() =>
            {
                C.RelatedMediaSelection = RelatedMediaSelection.LBClearLogo;
                C.RelatedMediaSelection = RelatedMediaSelection.None;
            });

            Assert.That(UiThread.Invoke(() => C.RelatedMediaSelection), Is.EqualTo(RelatedMediaSelection.LBClearLogo));
        }

        [TestCase(RelatedMediaSelection.LBBoxArtFront, "Box - Front")]
        [TestCase(RelatedMediaSelection.LBBoxArtBack, "Box - Back")]
        [TestCase(RelatedMediaSelection.LBBoxArt3D, "Box - 3D")]
        [TestCase(RelatedMediaSelection.LBBoxArtFrontRecon, "Box - Front - Reconstructed")]
        [TestCase(RelatedMediaSelection.LBBoxArtBackRecon, "Box - Back - Reconstructed")]
        [TestCase(RelatedMediaSelection.LBBoxArtFull, "Box - Full")]
        [TestCase(RelatedMediaSelection.LBBoxArtSpine, "Box - Spine")]
        [TestCase(RelatedMediaSelection.LBClearLogo, "Clear Logo")]
        [TestCase(RelatedMediaSelection.LBBanner, "Banner")]
        [TestCase(RelatedMediaSelection.LBTitleScreen, "Screenshot - Game Title")]
        [TestCase(RelatedMediaSelection.LBCartFront, "Cart - Front")]
        [TestCase(RelatedMediaSelection.LBCartBack, "Cart - Back")]
        [TestCase(RelatedMediaSelection.RABadgeIcon, "")]
        [TestCase(RelatedMediaSelection.RABoxArt, "")]
        public void LaunchBoxFolder_PerSelection(RelatedMediaSelection selection, string folder)
        {
            Assert.That(UiThread.Invoke(() => C.GetRelatedMediaSelectionFolder(selection)), Is.EqualTo(folder));
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        [Test, Category("Overlay")]
        public void Window_ShowsTheGameBadge_ByDefault()
        {
            string badge = RaImage("icon");
            UiThread.Invoke(() => C.RABadgeIconURI = badge);

            Form window = Open();

            Assert.That(ImageSource(window, badge), Is.EqualTo(badge));
            Assert.That(Overlay.Poll<int>(window, "document.querySelector('#image-asset').naturalWidth", x => x == 1), Is.EqualTo(1), "the picture loaded");
        }

        [Test, Category("Overlay")]
        public void SelectionChangedWhileOpen_ShowsThatPicture()
        {
            string badge = RaImage("icon");
            string box = RaImage("box");
            UiThread.Invoke(() =>
            {
                C.RABadgeIconURI = badge;
                C.RABoxArtURI = box;
            });
            Form window = Open();
            ImageSource(window, badge);

            // MainWindow: set the selection, then SetAllSettings(true).
            UiThread.Invoke(() =>
            {
                C.RelatedMediaSelection = RelatedMediaSelection.RABoxArt;
                C.SetAllSettings(true);
            });

            Assert.That(ImageSource(window, box), Is.EqualTo(box));
        }

        [Test, Category("Overlay")]
        public void LaunchBoxPicture_IsServedFromTheLaunchBoxFolder()
        {
            const string relative = "Images/Super Nintendo Entertainment System/Box - Front/Super Mario World-01.png";
            UiThread.Invoke(() =>
            {
                C.LBBoxFrontURI = relative;
                C.RelatedMediaSelection = RelatedMediaSelection.LBBoxArtFront;
            });

            Form window = Open();

            Assert.That(ImageSource(window, "http://appassets.tracker/" + relative), Is.EqualTo("http://appassets.tracker/" + relative));
            Assert.That(Overlay.Poll<int>(window, "document.querySelector('#image-asset').naturalWidth", x => x == 1), Is.EqualTo(1), "the file was served from the LaunchBox folder");
        }

        [Test, Category("Overlay")]
        public void Window_Opens_WithoutALaunchBoxFolder()
        {
            string badge = RaImage("icon");
            UiThread.Invoke(() =>
            {
                C.LaunchBoxFilePath = "";
                C.RABadgeIconURI = badge;
            });

            Form window = Open();

            Assert.That(ImageSource(window, badge), Is.EqualTo(badge));
        }

        // Start enables the "open window" buttons (MainWindow.StartButton_Click) before the first poll has loaded a
        // game and set the RA pictures (MainWindow.UpdateLaunchBoxReferences).
        [Test, Category("Overlay")]
        [Ignore("App bug: RelatedMediaController.UpdateImage (async void) calls imageUri.Contains on a null RA picture URI: NullReferenceException on the UI thread (RelatedMediaController.cs:122)")]
        public void Window_OpenedBeforeAGameIsLoaded_DoesNotThrow()
        {
            UiThread.Invoke(() => C.RABadgeIconURI = null);

            Open();

            string[] errors = UiThread.Run(async () =>
            {
                await Task.Delay(500);
                return Overlay.TakeUiErrors();
            });
            Assert.That(errors, Is.Empty, "unhandled on the UI thread: the app would show the WinForms crash dialog");
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<RelatedMediaWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<RelatedMediaController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<RelatedMediaController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
