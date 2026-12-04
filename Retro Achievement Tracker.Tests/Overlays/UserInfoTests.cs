using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The User Info overlay: rank, points, true points and ratio.
    [TestFixture]
    public class UserInfoTests
    {
        private CultureInfo uiCulture;
        private static UserInfoController C => UserInfoController.Instance;

        private static readonly string[] Fields = { "rank", "points", "true-points", "ratio" };

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // RetroRatio is formatted with the culture: pin it.
            uiCulture = UiThread.Invoke(() => Thread.CurrentThread.CurrentCulture);
            UiThread.Invoke(() => Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown() => UiThread.Invoke(() => Thread.CurrentThread.CurrentCulture = uiCulture);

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
            Overlay.Close<UserInfoController>(() => C.IsOpen);
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        private static UserSummary User(int rank, int points = 1000, int truePoints = 2500) =>
            new UserSummary { UserName = FakeRa.UserName, Rank = rank, TotalPoints = points, TotalTruePoints = truePoints, RichPresenceMsg = "Playing" };

        private static Form Open() => Overlay.Open<UserInfoController>(() => C.Show(), () => C.IsOpen);

        private static void AssertValues(Form window, string rank, string points, string truePoints, string ratio)
        {
            Assert.That(Overlay.Await(window, Js.Text("#rank-value"), rank), Is.EqualTo(rank));
            Assert.That(Overlay.Await(window, Js.Text("#points-value"), points), Is.EqualTo(points));
            Assert.That(Overlay.Await(window, Js.Text("#true-points-value"), truePoints), Is.EqualTo(truePoints));
            Assert.That(Overlay.Await(window, Js.Text("#ratio-value"), ratio), Is.EqualTo(ratio));
        }

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
            Assert.That(UiThread.Invoke(() => C.WindowBackgroundColor), Is.EqualTo("#FF00FF"));
        }

        // MainWindow has a "True Points" label box for each overlay (userInfoTruePointsTextBox, gameProgressTruePointsTextBox).
        [Test]
        [Ignore("App bug: UserInfoController.TruePointsName reads and writes stats_game_true_points_name, Game Progress's setting (stats_true_points_name is unused)")]
        public void TruePointsLabel_IsIndependentOfGameProgress()
        {
            UiThread.Invoke(() =>
            {
                C.TruePointsName = "User true points";
                GameProgressController.Instance.TruePointsName = "Game true points";
            });

            Assert.That(UiThread.Invoke(() => C.TruePointsName), Is.EqualTo("User true points"));
        }

        // MainWindow has a value outline size box for each overlay (userInfo..., gameProgressValuesFontOutlineNumericUpDown).
        [Test]
        [Ignore("App bug: GameProgressController.ValueOutlineSize reads and writes stats_value_outline_size, User Info's setting")]
        public void ValueOutlineSize_IsIndependentOfGameProgress()
        {
            UiThread.Invoke(() =>
            {
                C.ValueOutlineSize = 3;
                GameProgressController.Instance.ValueOutlineSize = 9;
            });

            Assert.That(UiThread.Invoke(() => C.ValueOutlineSize), Is.EqualTo(3));
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        [Test, Category("Overlay")]
        public void UserPushedBeforeOpening_IsShownWhenTheWindowOpens()
        {
            UiThread.Invoke(() => MainWindowPush.UserInfo(User(42)));

            Form window = Open();

            AssertValues(window, "42", "1000", "2500", "2.50");
            string[] names = UiThread.Invoke(() => new[] { C.RankName, C.PointsName, C.TruePointsName, C.RatioName });
            for (int i = 0; i < Fields.Length; i++)
            {
                Assert.That(Overlay.Await(window, Js.Text("#" + Fields[i] + "-name"), names[i].Trim() + ":"), Is.EqualTo(names[i].Trim() + ":"), Fields[i] + " label");
                Assert.That(Overlay.Await(window, Js.Displayed("#" + Fields[i]), true), Is.True, Fields[i] + " shown by default");
            }
        }

        [Test, Category("Overlay")]
        public void PollWhileOpen_UpdatesTheValues_AndRankZeroReadsNoRank()
        {
            UiThread.Invoke(() => MainWindowPush.UserInfo(User(42)));
            Form window = Open();
            AssertValues(window, "42", "1000", "2500", "2.50");

            UiThread.Invoke(() => MainWindowPush.UserInfo(User(0, points: 1200, truePoints: 3600)));

            AssertValues(window, "No Rank", "1200", "3600", "3.00");
        }

        [Test, Category("Overlay")]
        public void DisabledField_IsHidden_AndALabelChangeIsShown()
        {
            UiThread.Invoke(() =>
            {
                MainWindowPush.UserInfo(User(42));
                C.RankEnabled = false;
            });
            Form window = Open();
            Assert.That(Overlay.Await(window, Js.Hidden("#rank"), true), Is.True, "rank hidden");
            Assert.That(Overlay.Await(window, Js.Displayed("#points"), true), Is.True, "points still shown");

            UiThread.Invoke(() => C.PointsName = "Hardcore");

            Assert.That(Overlay.Await(window, Js.Text("#points-name"), "Hardcore:"), Is.EqualTo("Hardcore:"));
        }

        [Test, Category("Overlay")]
        public void SimpleFont_ColourAndFamily_ApplyToEveryLabelAndValue()
        {
            UiThread.Invoke(() => MainWindowPush.UserInfo(User(42)));
            Form window = Open();
            FontFamily font = UiThread.Invoke(() => Overlay.OtherFont(C.SimpleFontFamily));

            UiThread.Invoke(() =>
            {
                C.SimpleFontColor = "#123456";
                C.SimpleFontFamily = font;
            });

            string[] colours = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "color"), x => x.All(c => c == "rgb(18, 52, 86)"));
            Assert.That(colours, Has.Length.EqualTo(8).And.All.EqualTo("rgb(18, 52, 86)"));
            string[] families = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "fontFamily"), x => x.All(f => Overlay.FontName(f) == font.Name));
            Assert.That(families.Select(Overlay.FontName), Has.All.EqualTo(font.Name));
        }

        [Test, Category("Overlay")]
        public void AdvancedFont_NamesAndValues_GetTheirOwnColours()
        {
            UiThread.Invoke(() => MainWindowPush.UserInfo(User(42)));
            Form window = Open();

            UiThread.Invoke(() =>
            {
                C.AdvancedSettingsEnabled = true;
                C.NameColor = "#112233";
                C.ValueColor = "#445566";
            });

            string[] names = Overlay.Poll<string[]>(window, Js.AllStyles(".name", "color"), x => x.All(c => c == Overlay.Css("#112233")));
            string[] values = Overlay.Poll<string[]>(window, Js.AllStyles(".value", "color"), x => x.All(c => c == Overlay.Css("#445566")));
            Assert.That(names, Has.Length.EqualTo(4).And.All.EqualTo(Overlay.Css("#112233")));
            Assert.That(values, Has.Length.EqualTo(4).And.All.EqualTo(Overlay.Css("#445566")));
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<UserInfoWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<UserInfoController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<UserInfoController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
