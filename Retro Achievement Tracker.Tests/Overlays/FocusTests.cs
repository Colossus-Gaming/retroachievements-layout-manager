using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Properties;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Focus overlay: the achievement being hunted, or the game summary once everything is unlocked.
    [TestFixture]
    public class FocusTests
    {
        private FakeRa ra;
        private static FocusController C => FocusController.Instance;

        [OneTimeSetUp]
        public void OneTimeSetUp() => ra = new FakeRa();

        [OneTimeTearDown]
        public void OneTimeTearDown() => ra.Dispose();

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Overlay.CatchUiErrors();
            UiThread.Invoke(() =>
            {
                C.CurrentlyFocusedAchievement = null;
                C.CurrentGame = null;
            });
        }

        [TearDown]
        public void TearDown()
        {
            string[] errors = Overlay.TakeUiErrors();
            Overlay.Close<FocusController>(() => C.IsOpen);
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        private Achievement A(int id, int points = 5, DateTime? earned = null) => OverlayData.Achievement(ra.Url, id, earned, points);

        private static Form Open() => Overlay.Open<FocusController>(() => C.Show(), () => C.IsOpen);

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.RefocusBehavior), Is.EqualTo(RefocusBehaviorEnum.GO_TO_FIRST));
            Assert.That(UiThread.Invoke(() => new Size(C.WindowSizeX, C.WindowSizeY)), Is.EqualTo(new Size(700, 165)));
            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
        }

        [TestCase(RefocusBehaviorEnum.GO_TO_FIRST)]
        [TestCase(RefocusBehaviorEnum.GO_TO_PREVIOUS)]
        [TestCase(RefocusBehaviorEnum.GO_TO_NEXT)]
        [TestCase(RefocusBehaviorEnum.GO_TO_LAST)]
        public void RefocusBehavior_IsStoredByName(RefocusBehaviorEnum behavior)
        {
            UiThread.Invoke(() => C.RefocusBehavior = behavior);

            Assert.That(Settings.Default.focus_refocus_behavior, Is.EqualTo(behavior.ToString()));
            Assert.That(UiThread.Invoke(() => C.RefocusBehavior), Is.EqualTo(behavior));
        }

        [TestCase("")]
        [TestCase("go_to_last")]
        [TestCase("SOMETHING_ELSE")]
        public void RefocusBehavior_UnknownSetting_FallsBackToFirst(string stored)
        {
            Settings.Default.focus_refocus_behavior = stored;

            Assert.That(UiThread.Invoke(() => C.RefocusBehavior), Is.EqualTo(RefocusBehaviorEnum.GO_TO_FIRST));
        }

        [Test]
        public void SetFocus_KeepsTheFocusedAchievement_UntilADifferentOneComes()
        {
            Achievement first = A(1);
            Achievement sameId = A(1);
            sameId.Title = "Same id, new data";
            Achievement second = A(2);

            UiThread.Invoke(() => C.SetFocus(first));
            UiThread.Invoke(() => C.SetFocus(sameId));
            Assert.That(UiThread.Invoke(() => C.GetCurrentlyFocusedAchievement()), Is.SameAs(first), "same id: no refocus");

            UiThread.Invoke(() => C.SetFocus(second));
            Assert.That(UiThread.Invoke(() => C.GetCurrentlyFocusedAchievement()), Is.SameAs(second));

            UiThread.Invoke(() => C.SetFocus((Achievement)null));
            Assert.That(UiThread.Invoke(() => C.GetCurrentlyFocusedAchievement()), Is.Null);
        }

        [Test]
        public void SetFocus_Game_IsKeptForTheMasteryView()
        {
            GameInfo game = OverlayData.Game(ra.Url, "Super Mario World", new[] { A(1, earned: DateTime.UtcNow) });

            UiThread.Invoke(() => C.SetFocus(game));

            Assert.That(UiThread.Invoke(() => C.CurrentGame), Is.SameAs(game));
        }

        [Test]
        public void WindowSize_ChangedWhileClosed_IsStored()
        {
            UiThread.Invoke(() =>
            {
                C.WindowSizeX = 640;
                C.WindowSizeY = 200;
            });

            Assert.That(UiThread.Invoke(() => new Size(C.WindowSizeX, C.WindowSizeY)), Is.EqualTo(new Size(640, 200)));
            Assert.That(UiThread.Invoke(() => C.IsOpen), Is.False);
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        private static void AssertAchievementShown(Form window, Achievement achievement)
        {
            Assert.That(Overlay.Await(window, Js.Text("#title"), achievement.Title), Is.EqualTo(achievement.Title));
            Assert.That(Overlay.Await(window, Js.Text("#achievement-description"), achievement.Description), Is.EqualTo(achievement.Description));
            Assert.That(Overlay.Await(window, Js.Text("#achievement-points"), achievement.Points.ToString()), Is.EqualTo(achievement.Points.ToString()));
            Assert.That(Overlay.Await(window, Js.Attribute("#badge", "src"), achievement.BadgeUri), Is.EqualTo(achievement.BadgeUri));
            Assert.That(Overlay.Await(window, Js.Displayed("#achievement-description"), true), Is.True, "description shown");
            Assert.That(Overlay.Await(window, Js.Hidden("#mastery-description"), true), Is.True, "mastery summary hidden");
        }

        [Test, Category("Overlay")]
        public void FocusedAchievement_IsShown_WhenTheWindowOpens()
        {
            Achievement focused = A(11, points: 25);
            UiThread.Invoke(() => C.SetFocus(focused));

            Form window = Open();

            AssertAchievementShown(window, focused);
            Assert.That(Overlay.Eval<string>(window, Js.Style("#badge", "border")), Does.StartWith("0px"), "no gold border on a locked achievement");
        }

        [Test, Category("Overlay")]
        public void ChangingFocus_WhileOpen_ShowsTheNewAchievement()
        {
            UiThread.Invoke(() => C.SetFocus(A(21)));
            Form window = Open();
            AssertAchievementShown(window, A(21));

            Achievement next = A(22, points: 50);
            UiThread.Invoke(() => C.SetFocus(next));

            AssertAchievementShown(window, next);
        }

        [Test, Category("Overlay")]
        public void Mastery_WhenEverythingIsUnlocked_ShowsTheGameSummary()
        {
            Achievement[] all = { A(31, points: 5, earned: DateTime.UtcNow.AddDays(-2)), A(32, points: 10, earned: DateTime.UtcNow.AddDays(-1)), A(33, points: 25, earned: DateTime.UtcNow) };
            GameInfo game = OverlayData.Game(ra.Url, "Super Mario World", all);
            UiThread.Invoke(() => C.SetFocus(A(30)));
            Form window = Open();
            AssertAchievementShown(window, A(30));

            UiThread.Invoke(() => MainWindowPush.Mastery(game));

            Assert.That(Overlay.Await(window, Js.Text("#title"), "Super Mario World"), Is.EqualTo("Super Mario World"));
            Assert.That(Overlay.Await(window, Js.Text("#mastery-achievements"), "Cheevos:3"), Is.EqualTo("Cheevos:3"));
            Assert.That(Overlay.Await(window, Js.Text("#mastery-points"), "Points:40"), Is.EqualTo("Points:40"));
            Assert.That(Overlay.Await(window, Js.Attribute("#badge", "src"), game.BadgeUri), Is.EqualTo(game.BadgeUri));
            Assert.That(Overlay.Await(window, Js.Style("#badge", "border"), "4px solid gold"), Is.EqualTo("4px solid gold"));
            Assert.That(Overlay.Await(window, Js.Displayed("#mastery-description"), true), Is.True, "mastery summary shown");
            Assert.That(Overlay.Await(window, Js.Hidden("#achievement-description"), true), Is.True, "achievement description hidden");
        }

        [Test, Category("Overlay")]
        public void WindowSize_IsAppliedOnOpen_AndWhenChanged()
        {
            UiThread.Invoke(() =>
            {
                C.WindowSizeX = 640;
                C.WindowSizeY = 200;
            });
            Form window = Open();

            Assert.That(UiThread.Run(async () => { await UiThread.WaitFor(() => window.ClientSize == new Size(640, 200)); return window.ClientSize; }), Is.EqualTo(new Size(640, 200)));

            UiThread.Invoke(() =>
            {
                C.WindowSizeX = 720;
                C.WindowSizeY = 180;
            });

            Assert.That(UiThread.Invoke(() => window.ClientSize), Is.EqualTo(new Size(720, 180)));
        }

        [Test, Category("Overlay")]
        public void SimpleFont_ColourAndFamily_AreApplied()
        {
            UiThread.Invoke(() => C.SetFocus(A(41)));
            Form window = Open();
            AssertAchievementShown(window, A(41));
            FontFamily font = UiThread.Invoke(() => Overlay.OtherFont(C.SimpleFontFamily));

            UiThread.Invoke(() =>
            {
                C.SimpleFontColor = "#123456";
                C.SimpleFontFamily = font;
            });

            string[] colours = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "color"), x => x.All(c => c == "rgb(18, 52, 86)"));
            Assert.That(colours, Has.Length.EqualTo(5).And.All.EqualTo("rgb(18, 52, 86)"));
            Assert.That(Overlay.Await(window, Js.Style("#line", "backgroundColor"), "rgb(18, 52, 86)"), Is.EqualTo("rgb(18, 52, 86)"), "the line takes the font colour");
            Assert.That(Overlay.FontName(Overlay.Poll<string>(window, Js.Style("#title", "fontFamily"), x => Overlay.FontName(x) == font.Name)), Is.EqualTo(font.Name));
            Assert.That(Overlay.FontName(Overlay.Eval<string>(window, Js.Style("#achievement-description", "fontFamily"))), Is.EqualTo(font.Name));
        }

        [Test, Category("Overlay")]
        public void AdvancedFont_ColoursPerElement_AreApplied()
        {
            UiThread.Invoke(() => C.SetFocus(A(51)));
            Form window = Open();
            AssertAchievementShown(window, A(51));

            UiThread.Invoke(() =>
            {
                C.AdvancedSettingsEnabled = true;
                C.TitleColor = "#112233";
                C.DescriptionColor = "#445566";
                C.PointsColor = "#778899";
            });

            Assert.That(Overlay.Await(window, Js.Style("#title", "color"), Overlay.Css("#112233")), Is.EqualTo(Overlay.Css("#112233")));
            Assert.That(Overlay.Await(window, Js.Style("#achievement-description", "color"), Overlay.Css("#445566")), Is.EqualTo(Overlay.Css("#445566")));
            Assert.That(Overlay.Await(window, Js.Style("#achievement-points", "color"), Overlay.Css("#778899")), Is.EqualTo(Overlay.Css("#778899")));
        }

        [Test, Category("Overlay")]
        [Ignore("App bug: FocusWindow.SetFocus (async void) awaits ExecuteScriptAsync after Task.Delay; closing the window mid-sequence throws InvalidOperationException on the UI thread (FocusWindow.cs:132)")]
        public void ClosingTheWindow_DuringAFocusChange_DoesNotThrowOnTheUiThread()
        {
            UiThread.Invoke(() => C.SetFocus(A(61)));
            Form window = Open();
            AssertAchievementShown(window, A(61));
            Overlay.TakeUiErrors(includeFocusCloseBug: true);

            // An unlock moves the focus, and the streamer closes the window a moment later.
            UiThread.Invoke(() =>
            {
                C.SetFocus(A(62));
                window.Close();
            });

            // The focus sequence runs 2 x 200 ms past the close.
            string[] errors = UiThread.Run(async () =>
            {
                await Task.Delay(2000);
                return Overlay.TakeUiErrors(includeFocusCloseBug: true);
            });
            Assert.That(errors, Is.Empty, "unhandled on the UI thread: the app would show the WinForms crash dialog");
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<FocusWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<FocusController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<FocusController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
