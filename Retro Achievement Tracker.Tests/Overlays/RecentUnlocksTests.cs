using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Recent Unlocks overlay: the last unlocks, newest first, with the date, the description or nothing under
    // the line (#39), in local time or UTC (#34).
    [TestFixture]
    public class RecentUnlocksTests
    {
        private FakeRa ra;
        private static RecentUnlocksController C => RecentUnlocksController.Instance;

        // As RA sends them: UTC, Kind Unspecified. Oldest first. In July, when the UK is an hour off UTC too; near
        // midnight, so a zone either side of UTC also changes the date.
        private static readonly DateTime[] UnlockedUtc =
        {
            new DateTime(2024, 7, 10, 0, 30, 0),
            new DateTime(2024, 7, 11, 18, 5, 0),
            new DateTime(2024, 7, 12, 23, 30, 0)
        };

        [OneTimeSetUp]
        public void OneTimeSetUp() => ra = new FakeRa();

        [OneTimeTearDown]
        public void OneTimeTearDown() => ra.Dispose();

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Overlay.CatchUiErrors();
            UiThread.Invoke(() => C.SetAchievements(new List<Achievement>()));
        }

        [TearDown]
        public void TearDown()
        {
            // Close first: what closing throws belongs to this test.
            Overlay.Close<RecentUnlocksController>(() => C.IsOpen);
            string[] errors = Overlay.TakeUiErrors();
            UiThread.Invoke(() => C.SetAchievements(new List<Achievement>()));
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        private Achievement A(int id, DateTime? earnedUtc, int points = 5) => OverlayData.Achievement(ra.Url, id, earnedUtc, points);

        // 301 (oldest) .. 303 (newest).
        private List<Achievement> Unlocks() => UnlockedUtc.Select((date, i) => A(301 + i, date, points: 5 * (i + 1))).ToList();

        private static string BelowLine(Achievement achievement) => UiThread.Invoke(() => C.GetBelowLineText(achievement));

        // What the viewer reads for a UTC unlock time, converted with this machine's zone and culture on the UI thread.
        private static string LocalText(DateTime utc) => UiThread.Invoke(() => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString());

        private static string UtcText(DateTime utc) => UiThread.Invoke(() => utc.ToString());

        // Where local time is UTC at those dates, a missing or inverted conversion reads the same: nothing to tell.
        private static void AssumeLocalIsNotUtc()
        {
            Assume.That(UnlockedUtc.Select(x => TimeZoneInfo.Local.GetUtcOffset(DateTime.SpecifyKind(x, DateTimeKind.Utc))), Has.None.EqualTo(TimeSpan.Zero), "this machine's time zone is UTC at the test dates");
        }

        private Form Open()
        {
            return Overlay.Open<RecentUnlocksController>(() => C.Show(), () => C.IsOpen);
        }

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.BelowLine), Is.EqualTo("Date"));
            Assert.That(UiThread.Invoke(() => C.LocalTime), Is.True);
            Assert.That(UiThread.Invoke(() => C.MaxListSize), Is.EqualTo(5));
            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
        }

        [Test]
        public void BelowLine_Description_ShowsTheDescription()
        {
            UiThread.Invoke(() => C.BelowLine = "Description");

            Assert.That(BelowLine(A(1, UnlockedUtc[0])), Is.EqualTo("Description of 1"));
        }

        [Test]
        public void BelowLine_Nothing_ShowsNothing()
        {
            UiThread.Invoke(() => C.BelowLine = "Nothing");

            Assert.That(BelowLine(A(1, UnlockedUtc[0])), Is.EqualTo(""));
        }

        [Test]
        public void BelowLine_Date_InLocalTime_ConvertsRaUtc()
        {
            AssumeLocalIsNotUtc();
            UiThread.Invoke(() =>
            {
                C.BelowLine = "Date";
                C.LocalTime = true;
            });

            Assert.That(BelowLine(A(1, UnlockedUtc[0])), Is.EqualTo(LocalText(UnlockedUtc[0])));
        }

        [Test]
        public void BelowLine_Date_InUtc_ShowsRaUtcAsSent()
        {
            AssumeLocalIsNotUtc();
            UiThread.Invoke(() => C.LocalTime = false);

            Assert.That(BelowLine(A(1, UnlockedUtc[0])), Is.EqualTo(UtcText(UnlockedUtc[0])));
        }

        [Test]
        public void BelowLine_Date_TimesStampedLocallyByTheApp_AreConvertedOnlyForUtc()
        {
            AssumeLocalIsNotUtc();
            // An unlock the app stamped itself (DateTime.Now, Kind Local).
            DateTime local = DateTime.SpecifyKind(DateTime.SpecifyKind(UnlockedUtc[1], DateTimeKind.Utc).ToLocalTime(), DateTimeKind.Local);
            Achievement achievement = A(1, null);
            achievement.DateEarned = local;

            UiThread.Invoke(() => C.LocalTime = true);
            Assert.That(BelowLine(achievement), Is.EqualTo(LocalText(UnlockedUtc[1])), "local stays local");

            UiThread.Invoke(() => C.LocalTime = false);
            Assert.That(BelowLine(achievement), Is.EqualTo(UtcText(UnlockedUtc[1])), "converted back to UTC");
        }

        [Test]
        public void BelowLine_Date_NotUnlocked_ShowsNothing()
        {
            Assert.That(BelowLine(A(1, null)), Is.EqualTo(""));
        }

        [Test]
        public void BelowLine_UnknownChoice_ShowsTheDate()
        {
            UiThread.Invoke(() => C.BelowLine = "Something else");

            Assert.That(BelowLine(A(1, UnlockedUtc[0])), Is.EqualTo(LocalText(UnlockedUtc[0])));
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        private static string[] EntryIds(Form window, string[] expected) => Overlay.AwaitAll(window, Js.All(".achievement", "e.id"), expected);

        [Test, Category("Overlay")]
        public void Unlocks_AreListedNewestFirst_WithTitlePointsAndLocalDate()
        {
            UiThread.Invoke(() => C.SetAchievements(Unlocks()));

            Form window = Open();

            string[] ids = { "achievement-303", "achievement-302", "achievement-301" };
            Assert.That(EntryIds(window, ids), Is.EqualTo(ids));
            Assert.That(Overlay.Eval<string[]>(window, Js.AllTexts(".title")), Is.EqualTo(new[] { "Achievement 303", "Achievement 302", "Achievement 301" }));
            Assert.That(Overlay.Eval<string[]>(window, Js.AllTexts(".points")), Is.EqualTo(new[] { "15", "10", "5" }));
            Assert.That(Overlay.Eval<string[]>(window, Js.All(".badge", "e.getAttribute('src')")), Is.EqualTo(new[] { ra.Url + "/Badge/303.png", ra.Url + "/Badge/302.png", ra.Url + "/Badge/301.png" }));
            AssumeLocalIsNotUtc();
            string[] dates = UnlockedUtc.Reverse().Select(LocalText).ToArray();
            Assert.That(Overlay.AwaitAll(window, Js.AllTexts(".date"), dates), Is.EqualTo(dates));
        }

        [Test, Category("Overlay")]
        public void BelowLine_ChangedWhileOpen_RedrawsTheList()
        {
            UiThread.Invoke(() => C.SetAchievements(Unlocks()));
            Form window = Open();
            EntryIds(window, new[] { "achievement-303", "achievement-302", "achievement-301" });

            UiThread.Invoke(() => C.BelowLine = "Description");
            string[] descriptions = { "Description of 303", "Description of 302", "Description of 301" };
            Assert.That(Overlay.AwaitAll(window, Js.AllTexts(".date"), descriptions), Is.EqualTo(descriptions));

            UiThread.Invoke(() => C.BelowLine = "Nothing");
            Assert.That(Overlay.AwaitAll(window, Js.AllTexts(".date"), new[] { "", "", "" }), Is.EqualTo(new[] { "", "", "" }));

            UiThread.Invoke(() =>
            {
                C.BelowLine = "Date";
                C.LocalTime = false;
            });
            string[] utc = UnlockedUtc.Reverse().Select(UtcText).ToArray();
            Assert.That(Overlay.AwaitAll(window, Js.AllTexts(".date"), utc), Is.EqualTo(utc));
        }

        [Test, Category("Overlay")]
        public void MaxListSize_KeepsOnlyTheNewest()
        {
            UiThread.Invoke(() =>
            {
                C.MaxListSize = 2;
                C.SetAchievements(Unlocks());
            });

            Form window = Open();

            string[] ids = { "achievement-303", "achievement-302" };
            Assert.That(EntryIds(window, ids), Is.EqualTo(ids));
        }

        [Test, Category("Overlay")]
        public void NewUnlockWhileOpen_GoesOnTop()
        {
            UiThread.Invoke(() => C.SetAchievements(Unlocks()));
            Form window = Open();
            EntryIds(window, new[] { "achievement-303", "achievement-302", "achievement-301" });

            List<Achievement> more = Unlocks();
            more.Add(A(304, UnlockedUtc[2].AddHours(1), points: 50));
            UiThread.Invoke(() => C.SetAchievements(more));

            string[] ids = { "achievement-304", "achievement-303", "achievement-302", "achievement-301" };
            Assert.That(EntryIds(window, ids), Is.EqualTo(ids));
            Assert.That(Overlay.Eval<string>(window, Js.Text("#achievement-304 .points")), Is.EqualTo("50"));
        }

        [Test, Category("Overlay")]
        public void SimpleFont_ColourAndFamily_ApplyToTitleDateAndPoints()
        {
            UiThread.Invoke(() => C.SetAchievements(Unlocks()));
            Form window = Open();
            EntryIds(window, new[] { "achievement-303", "achievement-302", "achievement-301" });
            FontFamily font = UiThread.Invoke(() => Overlay.OtherFont(C.SimpleFontFamily));

            UiThread.Invoke(() =>
            {
                C.SimpleFontColor = "#123456";
                C.SimpleFontFamily = font;
            });

            string[] colours = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "color"), x => x.Length == 9 && x.All(c => c == "rgb(18, 52, 86)"));
            Assert.That(colours, Has.Length.EqualTo(9).And.All.EqualTo("rgb(18, 52, 86)"));
            Assert.That(Overlay.Eval<string[]>(window, Js.AllStyles(".line", "backgroundColor")), Has.All.EqualTo("rgb(18, 52, 86)"), "the line takes the font colour");
            string[] families = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "fontFamily"), x => x.All(f => Overlay.FontName(f) == font.Name));
            Assert.That(families.Select(Overlay.FontName), Has.All.EqualTo(font.Name));
        }

        [Test, Category("Overlay")]
        public void AdvancedFont_TitleDateAndPoints_GetTheirOwnColours()
        {
            UiThread.Invoke(() => C.SetAchievements(Unlocks()));
            Form window = Open();
            EntryIds(window, new[] { "achievement-303", "achievement-302", "achievement-301" });

            UiThread.Invoke(() =>
            {
                C.AdvancedSettingsEnabled = true;
                C.TitleColor = "#112233";
                C.DateColor = "#445566";
                C.PointsColor = "#778899";
            });

            Assert.That(Overlay.Poll<string[]>(window, Js.AllStyles(".title", "color"), x => x.All(c => c == Overlay.Css("#112233"))), Has.All.EqualTo(Overlay.Css("#112233")));
            Assert.That(Overlay.Poll<string[]>(window, Js.AllStyles(".date", "color"), x => x.All(c => c == Overlay.Css("#445566"))), Has.All.EqualTo(Overlay.Css("#445566")));
            Assert.That(Overlay.Poll<string[]>(window, Js.AllStyles(".points", "color"), x => x.All(c => c == Overlay.Css("#778899"))), Has.All.EqualTo(Overlay.Css("#778899")));
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<RecentUnlocksWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<RecentUnlocksController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<RecentUnlocksController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
