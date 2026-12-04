using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Game Info overlay: title, developer, publisher, genre, console and release date of the game being played.
    [TestFixture]
    public class GameInfoTests
    {
        private FakeRa ra;
        private static GameInfoController C => GameInfoController.Instance;

        private static readonly string[] Fields = { "title", "developer", "publisher", "genre", "console", "release-date" };

        [OneTimeSetUp]
        public void OneTimeSetUp() => ra = new FakeRa();

        [OneTimeTearDown]
        public void OneTimeTearDown() => ra.Dispose();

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
            Overlay.Close<GameInfoController>(() => C.IsOpen);
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        private GameInfo Game(string title, string developer = "Nintendo EAD")
        {
            GameInfo game = OverlayData.Game(ra.Url, title, new[] { OverlayData.Achievement(ra.Url, 1) });
            game.Developer = developer;
            return game;
        }

        private static Form Open() => Overlay.Open<GameInfoController>(() => C.Show(), () => C.IsOpen);

        private static void AssertShows(Form window, GameInfo game)
        {
            Assert.That(Overlay.Await(window, Js.Text("#title-value"), game.Title), Is.EqualTo(game.Title));
            Assert.That(Overlay.Await(window, Js.Text("#developer-value"), game.Developer), Is.EqualTo(game.Developer));
            Assert.That(Overlay.Await(window, Js.Text("#publisher-value"), game.Publisher), Is.EqualTo(game.Publisher));
            Assert.That(Overlay.Await(window, Js.Text("#genre-value"), game.Genre), Is.EqualTo(game.Genre));
            Assert.That(Overlay.Await(window, Js.Text("#console-value"), game.ConsoleName), Is.EqualTo(game.ConsoleName));
            Assert.That(Overlay.Await(window, Js.Text("#release-date-value"), game.Released), Is.EqualTo(game.Released));
        }

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
            Assert.That(UiThread.Invoke(() => C.WindowBackgroundColor), Is.EqualTo("#FF00FF"));
        }

        [Test]
        public void Values_PushedWhileClosed_DoNotTouchTheWindow()
        {
            Assert.That((Action)(() => UiThread.Invoke(() => MainWindowPush.GameInfo(Game("Closed")))), Throws.Nothing);
            Assert.That(UiThread.Invoke(() => C.IsOpen), Is.False);
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        [Test, Category("Overlay")]
        public void GamePushedBeforeOpening_IsShownWhenTheWindowOpens()
        {
            GameInfo game = Game("Super Mario World");
            Assert.That(game.ConsoleName, Is.Not.Empty, "precondition: console id maps to a name");
            UiThread.Invoke(() => MainWindowPush.GameInfo(game));

            Form window = Open();

            AssertShows(window, game);
            string[] names = UiThread.Invoke(() => new[] { C.TitleName, C.DeveloperName, C.PublisherName, C.GenreName, C.ConsoleName, C.ReleasedDateName });
            for (int i = 0; i < Fields.Length; i++)
            {
                string expected = names[i].Trim() + ":";
                Assert.That(Overlay.Await(window, Js.Text("#" + Fields[i] + "-name"), expected), Is.EqualTo(expected), Fields[i] + " label");
                Assert.That(Overlay.Await(window, Js.Displayed("#" + Fields[i]), true), Is.True, Fields[i] + " shown by default");
            }
        }

        [Test, Category("Overlay")]
        public void GameChangedWhileOpen_UpdatesEveryValue()
        {
            UiThread.Invoke(() => MainWindowPush.GameInfo(Game("Super Mario World")));
            Form window = Open();
            AssertShows(window, Game("Super Mario World"));

            GameInfo next = Game("Donkey Kong Country", developer: "Rare");
            next.Publisher = "Nintendo of America";
            next.Genre = "Platform";
            next.Released = "1994-11-21";
            next.ConsoleId = 7;
            UiThread.Invoke(() => MainWindowPush.GameInfo(next));

            AssertShows(window, next);
        }

        [Test, Category("Overlay")]
        public void Title_MovesALeadingThe_AndBreaksAfterTheColon()
        {
            UiThread.Invoke(() => MainWindowPush.GameInfo(Game("Legend of Zelda, The: A Link to the Past")));

            Form window = Open();

            const string expected = "The Legend of Zelda: A Link to the Past";
            Assert.That(Overlay.Await(window, Js.Text("#title-value"), expected), Is.EqualTo(expected));
            Assert.That(Overlay.Eval<bool>(window, Js.Exists("#title-value br")), Is.True, "line break after the colon");
        }

        [Test, Category("Overlay")]
        [Ignore("App bug: GameInfoWindow.Set*Value pastes the value into setXValue(\"{0}\") unescaped; a quote breaks the script and the field stays empty")]
        public void Value_WithQuotesAndBackslash_IsShownAsIs()
        {
            // Homebrew and hack titles carry quotes; developer credits carry anything.
            GameInfo game = Game("Super Mario World", developer: "Team \"Shell\" \\ Co");
            UiThread.Invoke(() => MainWindowPush.GameInfo(game));

            Form window = Open();

            Assert.That(Overlay.Await(window, Js.Text("#developer-value"), game.Developer), Is.EqualTo(game.Developer));
        }

        [Test, Category("Overlay")]
        public void DisabledField_IsHidden_AndComesBackWhenEnabled()
        {
            UiThread.Invoke(() =>
            {
                MainWindowPush.GameInfo(Game("Super Mario World"));
                C.DeveloperEnabled = false;
            });
            Form window = Open();

            Assert.That(Overlay.Await(window, Js.Hidden("#developer"), true), Is.True, "developer hidden");
            Assert.That(Overlay.Await(window, Js.Displayed("#publisher"), true), Is.True, "others still shown");

            UiThread.Invoke(() => C.DeveloperEnabled = true);

            Assert.That(Overlay.Await(window, Js.Displayed("#developer"), true), Is.True, "developer shown again");
        }

        [Test, Category("Overlay")]
        public void FieldLabel_ChangedWhileOpen_IsShown_AndAnEmptyLabelHasNoColon()
        {
            UiThread.Invoke(() => MainWindowPush.GameInfo(Game("Super Mario World")));
            Form window = Open();

            UiThread.Invoke(() =>
            {
                C.DeveloperName = "  Studio ";
                C.GenreName = " ";
            });

            Assert.That(Overlay.Await(window, Js.Text("#developer-name"), "Studio:"), Is.EqualTo("Studio:"));
            Assert.That(Overlay.Await(window, Js.Text("#genre-name"), ""), Is.EqualTo(""));
        }

        [Test, Category("Overlay")]
        public void SimpleFont_ColourAndFamily_ApplyToEveryLabelAndValue()
        {
            UiThread.Invoke(() => MainWindowPush.GameInfo(Game("Super Mario World")));
            Form window = Open();
            FontFamily font = UiThread.Invoke(() => Overlay.OtherFont(C.SimpleFontFamily));

            UiThread.Invoke(() =>
            {
                C.SimpleFontColor = "#123456";
                C.SimpleFontFamily = font;
            });

            string[] colours = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "color"), x => x.All(c => c == "rgb(18, 52, 86)"));
            Assert.That(colours, Has.Length.EqualTo(12).And.All.EqualTo("rgb(18, 52, 86)"));
            string[] families = Overlay.Poll<string[]>(window, Js.AllStyles(".has-font", "fontFamily"), x => x.All(f => Overlay.FontName(f) == font.Name));
            Assert.That(families.Select(Overlay.FontName), Has.All.EqualTo(font.Name));
        }

        [Test, Category("Overlay")]
        public void AdvancedFont_NamesAndValues_GetTheirOwnColours()
        {
            UiThread.Invoke(() => MainWindowPush.GameInfo(Game("Super Mario World")));
            Form window = Open();

            UiThread.Invoke(() =>
            {
                C.AdvancedSettingsEnabled = true;
                C.NameColor = "#112233";
                C.ValueColor = "#445566";
            });

            string[] names = Overlay.Poll<string[]>(window, Js.AllStyles(".name", "color"), x => x.All(c => c == Overlay.Css("#112233")));
            string[] values = Overlay.Poll<string[]>(window, Js.AllStyles(".value", "color"), x => x.All(c => c == Overlay.Css("#445566")));
            Assert.That(names, Has.Length.EqualTo(6).And.All.EqualTo(Overlay.Css("#112233")));
            Assert.That(values, Has.Length.EqualTo(6).And.All.EqualTo(Overlay.Css("#445566")));
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<GameInfoWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<GameInfoController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<GameInfoController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
