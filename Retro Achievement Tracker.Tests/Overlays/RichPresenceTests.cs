using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Rich Presence overlay (#37): the text, its stream label, and how it survives odd text and a locked label.
    [TestFixture]
    public class RichPresenceTests
    {
        private static RichPresenceController C => RichPresenceController.Instance;
        private static string LabelPath => Path.Combine(TestEnvironment.WorkDir, "stream-labels", "rich-presence.txt");

        private static string Label => File.Exists(LabelPath) ? File.ReadAllText(LabelPath) : null;

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Overlay.CatchUiErrors();
            // Start from a known message: the controller only pushes changes.
            UiThread.Invoke(() => C.SetRichPresence("reset " + Guid.NewGuid()));
        }

        [TearDown]
        public void TearDown()
        {
            // Close first: what closing throws belongs to this test.
            Overlay.Close<RichPresenceController>(() => C.IsOpen);
            string[] errors = Overlay.TakeUiErrors();
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        private static Form Open() => Overlay.Open<RichPresenceController>(() => C.Show(), () => C.IsOpen);

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.FontColor), Is.EqualTo("#000000"));
            Assert.That(UiThread.Invoke(() => C.WindowBackgroundColor), Is.EqualTo("#FF00FF"));
            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
        }

        [Test, Category("Overlay")]
        public void SetRichPresence_AfterTheWindowClosed_LeavesTheStreamLabelEmpty()
        {
            Open();
            Overlay.Close<RichPresenceController>(() => C.IsOpen);

            // A later user fetch (after an unlock) still passes the text on.
            UiThread.Invoke(() => C.SetRichPresence("Exploring World 1"));

            Assert.That(Label, Is.Empty, "Rich Presence is only fetched while the window is open: closed, the label would go stale");
        }

        [Test]
        public void SetRichPresence_Null_EmptiesTheStreamLabel()
        {
            UiThread.Invoke(() => C.SetRichPresence("Something"));
            UiThread.Invoke(() => C.SetRichPresence(null));

            Assert.That(Label, Is.EqualTo(string.Empty));
        }

        [Test, Category("Overlay")]
        public void SetRichPresence_LockedLabel_DoesNotThrow_AndTheNextPollRetries()
        {
            string message = "Boss fight " + Guid.NewGuid();
            Open();

            using (new FileStream(LabelPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That((Action)(() => UiThread.Invoke(() => C.SetRichPresence(message))), Throws.Nothing, "a locked label must not stop the poll");
            }
            Assert.That(Label, Is.Not.EqualTo(message), "precondition: the write failed");

            // Same text on the next poll: nothing changed on RA's side, but the label is still stale.
            UiThread.Invoke(() => C.SetRichPresence(message));

            Assert.That(Label, Is.EqualTo(message));
        }

        [Test]
        public void SetRichPresence_Unchanged_DoesNotRewriteTheLabel()
        {
            UiThread.Invoke(() => C.SetRichPresence("Same text"));
            File.WriteAllText(LabelPath, "written by someone else");

            UiThread.Invoke(() => C.SetRichPresence("Same text"));

            Assert.That(Label, Is.EqualTo("written by someone else"));
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        [Test, Category("Overlay")]
        public void Window_ShowsTheMessageSetBeforeItOpened_AndWritesTheLabel()
        {
            UiThread.Invoke(() => C.SetRichPresence("Before opening"));

            Form window = Open();

            Assert.That(Overlay.Await(window, Js.Text("#message"), "Before opening"), Is.EqualTo("Before opening"));
            Assert.That(Label, Is.EqualTo("Before opening"));
        }

        [Test, Category("Overlay")]
        public void Window_ShowsFreeText_Verbatim_NotAsMarkup()
        {
            // Set developers write anything: quotes, backslashes, markup, a closing script tag, emoji.
            const string text = "Lv \"5\" \\ 'Boss' <b>bold</b> & </script> ❤ done";
            Form window = Open();

            UiThread.Invoke(() => C.SetRichPresence(text));

            Assert.That(Overlay.Await(window, Js.Text("#message"), text), Is.EqualTo(text));
            Assert.That(Overlay.Eval<bool>(window, Js.Exists("#message b")), Is.False, "markup is shown as text, not parsed");
            Assert.That(Label, Is.EqualTo(text));
        }

        [Test, Category("Overlay")]
        public void ClosingTheWindow_EmptiesTheMessageAndLabel()
        {
            Form window = Open();
            UiThread.Invoke(() => C.SetRichPresence("Playing"));
            Assert.That(Overlay.Await(window, Js.Text("#message"), "Playing"), Is.EqualTo("Playing"));

            Overlay.Close<RichPresenceController>(() => C.IsOpen);

            Assert.That(Label, Is.EqualTo(string.Empty), "Rich Presence is only fetched while the window is open");
            Form reopened = Open();
            Assert.That(Overlay.Await(reopened, Js.Text("#message"), ""), Is.EqualTo(""), "no stale text when it opens again");
        }

        [Test, Category("Overlay")]
        public void FontColorAndFamily_AreApplied()
        {
            Form window = Open();
            FontFamily font = UiThread.Invoke(() => Overlay.OtherFont(C.FontFamily));

            UiThread.Invoke(() =>
            {
                C.FontColor = "#123456";
                C.FontFamily = font;
            });

            Assert.That(Overlay.Await(window, Js.Style("#message", "color"), "rgb(18, 52, 86)"), Is.EqualTo("rgb(18, 52, 86)"));
            Assert.That(Overlay.FontName(Overlay.Poll<string>(window, Js.Style("#message", "fontFamily"), x => Overlay.FontName(x) == font.Name)), Is.EqualTo(font.Name));
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<RichPresenceWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Transparency.ShowAppliesSavedTransparency<RichPresenceController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Transparency.OpaqueThenToggle<RichPresenceController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
        }
    }
}
