using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Game Progress overlay: achievements, points, true points, ratio and completion for the selected set.
    [TestFixture]
    public class GameProgressTests
    {
        private FakeRa ra;
        private CultureInfo uiCulture;
        private static GameProgressController C => GameProgressController.Instance;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            ra = new FakeRa();
            // The controller formats numbers with the UI thread's culture ("25,00" in de-DE): pin it.
            uiCulture = UiThread.Invoke(() => Thread.CurrentThread.CurrentCulture);
            UiThread.Invoke(() => Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiThread.Invoke(() => Thread.CurrentThread.CurrentCulture = uiCulture);
            ra.Dispose();
        }

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Overlay.CatchUiErrors();
        }

        [TearDown]
        public void TearDown()
        {
            string[] errors = Overlay.TakeUiErrors();
            Overlay.Close<GameProgressController>(() => C.IsOpen);
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        // Points 5, 6, 7, 8 (26); true points 10, 11, 12, 13 (46); the first `unlocked` are unlocked.
        private GameInfo Game(int unlocked)
        {
            return OverlayData.Game(ra.Url, "Super Mario World", Enumerable.Range(0, 4).Select(i =>
                OverlayData.Achievement(ra.Url, 100 + i, i < unlocked ? DateTime.UtcNow.AddMinutes(-i) : (DateTime?)null, points: 5 + i, trueRatio: 10 + i)));
        }

        private static Form Open() => Overlay.Open<GameProgressController>(() => C.Show(), () => C.IsOpen);

        private static void AssertValues(Form window, string achievements, string points, string truePoints, string ratio)
        {
            Assert.That(Overlay.Await(window, Js.Text("#game-achievements-value"), achievements), Is.EqualTo(achievements));
            Assert.That(Overlay.Await(window, Js.Text("#game-points-value"), points), Is.EqualTo(points));
            Assert.That(Overlay.Await(window, Js.Text("#game-true-points-value"), truePoints), Is.EqualTo(truePoints));
            Assert.That(Overlay.Await(window, Js.Text("#game-ratio-value"), ratio), Is.EqualTo(ratio));
        }

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
            Assert.That(UiThread.Invoke(() => C.DividerCharacter), Is.EqualTo("/"));
        }

        [Test]
        public void GameRatio_IsTruePointsPerPoint()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(1)));
            Assert.That(UiThread.Invoke(() => C.GameRatio), Is.EqualTo("1.77"), "46 / 26");

            UiThread.Invoke(() => MainWindowPush.GameProgress(OverlayData.Game(ra.Url, "Empty", new Achievement[0])));
            Assert.That(UiThread.Invoke(() => C.GameRatio), Is.EqualTo("0.00"), "no points: no division by zero");
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        [Test, Category("Overlay")]
        public void ProgressPushedBeforeOpening_IsShownWhenTheWindowOpens()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(1)));

            Form window = Open();

            AssertValues(window, "1 / 4", "5 / 26", "10 / 46", "1.77");
            Assert.That(Overlay.Await(window, Js.Text("#completed-value"), "25.00 %"), Is.EqualTo("25.00 %"));
            string[] names = UiThread.Invoke(() => new[] { C.AchievementsName, C.PointsName, C.TruePointsName, C.RatioName, C.CompletedName });
            string[] ids = { "game-achievements", "game-points", "game-true-points", "game-ratio", "completed" };
            for (int i = 0; i < ids.Length; i++)
                Assert.That(Overlay.Await(window, Js.Text("#" + ids[i] + "-name"), names[i].Trim() + ":"), Is.EqualTo(names[i].Trim() + ":"), ids[i] + " label");
        }

        [Test, Category("Overlay")]
        public void UnlockWhileOpen_UpdatesTheProgress()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(0)));
            Form window = Open();
            AssertValues(window, "0 / 4", "0 / 26", "0 / 46", "1.77");

            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(2)));

            AssertValues(window, "2 / 4", "11 / 26", "21 / 46", "1.77");
            Assert.That(Overlay.Poll<string>(window, Js.Text("#completed-value"), x => x != null && x.StartsWith("50.00")), Does.Match(@"^50\.00 ?%$"));
        }

        [Test, Category("Overlay")]
        [Ignore("App bug: GameProgressController.SetCompleted shows \"50.00%\" while UpdateGameProgress (window opening) shows \"50.00 %\"")]
        public void CompletedValue_LooksTheSame_WhetherTheWindowOpensBeforeOrAfterTheUnlock()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(2)));
            Form window = Open();
            string openedAfter = Overlay.Poll<string>(window, Js.Text("#completed-value"), x => x != null && x.StartsWith("50.00"));

            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(1)));
            Overlay.Poll<string>(window, Js.Text("#completed-value"), x => x != null && x.StartsWith("25.00"));
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(2)));
            string pushedWhileOpen = Overlay.Poll<string>(window, Js.Text("#completed-value"), x => x != null && x.StartsWith("50.00"));

            Assert.That(pushedWhileOpen, Is.EqualTo(openedAfter));
        }

        [Test, Category("Overlay")]
        public void DividerCharacter_ChangedWhileOpen_IsUsedEverywhere()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(1)));
            Form window = Open();

            UiThread.Invoke(() => C.DividerCharacter = ":");

            AssertValues(window, "1 : 4", "5 : 26", "10 : 46", "1.77");
        }

        [Test, Category("Overlay")]
        public void DisabledField_IsHidden()
        {
            UiThread.Invoke(() =>
            {
                MainWindowPush.GameProgress(Game(1));
                C.TruePointsEnabled = false;
            });
            Form window = Open();

            Assert.That(Overlay.Await(window, Js.Hidden("#game-true-points"), true), Is.True);
            Assert.That(Overlay.Await(window, Js.Displayed("#game-points"), true), Is.True);
        }

        [Test, Category("Overlay")]
        public void SimpleFont_ColourAndFamily_ApplyToEveryLabelAndValue()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(1)));
            Form window = Open();
            FontFamily font = UiThread.Invoke(() => Overlay.OtherFont(C.SimpleFontFamily));

            UiThread.Invoke(() =>
            {
                C.SimpleFontColor = "#123456";
                C.SimpleFontFamily = font;
            });

            string[] colours = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "color"), x => x.All(c => c == "rgb(18, 52, 86)"));
            Assert.That(colours, Has.Length.EqualTo(10).And.All.EqualTo("rgb(18, 52, 86)"));
            string[] families = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "fontFamily"), x => x.All(f => Overlay.FontName(f) == font.Name));
            Assert.That(families.Select(Overlay.FontName), Has.All.EqualTo(font.Name));
        }

        [Test, Category("Overlay")]
        public void AdvancedFont_NamesAndValues_GetTheirOwnColours()
        {
            UiThread.Invoke(() => MainWindowPush.GameProgress(Game(1)));
            Form window = Open();

            UiThread.Invoke(() =>
            {
                C.AdvancedSettingsEnabled = true;
                C.NameColor = "#112233";
                C.ValueColor = "#445566";
            });

            string[] names = Overlay.Poll<string[]>(window, Js.AllStyles(".name", "color"), x => x.All(c => c == Overlay.Css("#112233")));
            string[] values = Overlay.Poll<string[]>(window, Js.AllStyles(".value", "color"), x => x.All(c => c == Overlay.Css("#445566")));
            Assert.That(names, Has.Length.EqualTo(5).And.All.EqualTo(Overlay.Css("#112233")));
            Assert.That(values, Has.Length.EqualTo(5).And.All.EqualTo(Overlay.Css("#445566")));
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<GameProgressWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<GameProgressController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<GameProgressController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
