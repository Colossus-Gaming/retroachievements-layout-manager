using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The Achievement List overlay: every achievement of the set as a badge grid, locked ones under a lock.
    [TestFixture]
    public class AchievementListTests
    {
        private FakeRa ra;
        private static AchievementListController C => AchievementListController.Instance;

        [OneTimeSetUp]
        public void OneTimeSetUp() => ra = new FakeRa();

        [OneTimeTearDown]
        public void OneTimeTearDown() => ra.Dispose();

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Overlay.CatchUiErrors();
            // The controller remembers the last game's lists. One badge, so every window a test opens has a redraw
            // to wait for.
            UiThread.Invoke(() => C.UpdateAchievementList(new List<Achievement>(), Locked(9), true));
        }

        [TearDown]
        public void TearDown()
        {
            // Close first: what closing throws belongs to this test.
            Overlay.Close<AchievementListController>(() => C.IsOpen);
            string[] errors = Overlay.TakeUiErrors();
            TestEnvironment.ResetSettings();
            Assert.That(errors, Is.Empty, "exceptions on the UI thread");
        }

        private Achievement A(int id, bool unlocked) => OverlayData.Achievement(ra.Url, id, unlocked ? DateTime.UtcNow.AddMinutes(-id) : (DateTime?)null);

        private List<Achievement> Unlocked(params int[] ids) => ids.Select(x => A(x, true)).ToList();
        private List<Achievement> Locked(params int[] ids) => ids.Select(x => A(x, false)).ToList();

        // As MainWindow's "open window" button does: show, then push the lists while the page is still loading.
        // Returns once the list is drawn: the redraw is async void with up to 2.6 s of delays and reaches the window
        // through the controller's static field, so one left running past TearDown draws into the next test's window.
        private Form Open(List<Achievement> unlocked, List<Achievement> locked)
        {
            Form window = Overlay.Open<AchievementListController>(() =>
            {
                C.Show();
                C.UpdateAchievementList(unlocked, locked, true);
            }, () => C.IsOpen);
            AssertDrawn(window, unlocked.Concat(locked).Select(x => x.Id).ToArray());
            return window;
        }

        private static void AssertDrawn(Form window, params int[] ids)
        {
            string[] expected = ids.Select(x => "achievement-" + x).ToArray();
            Assert.That(Ids(window, expected), Is.EquivalentTo(expected), "the list is drawn");
        }

        private static bool[] LockedFlags(Form window, int[] ids, bool[] expected)
        {
            string expression = "[" + string.Join(",", ids.Select(id => Js.Exists("#achievement-" + id + "-locked-image"))) + "]";
            return Overlay.Poll<bool[]>(window, expression, x => x.SequenceEqual(expected));
        }

        private static string[] Ids(Form window, string[] expected)
        {
            return Overlay.Poll<string[]>(window, Js.All("#achievement-list > .achievement", "e.id"), x => x.OrderBy(y => y).SequenceEqual(expected.OrderBy(y => y)));
        }

        // ---- Controller --------------------------------------------------------------------------------------------

        [Test]
        public void Settings_RoundTrip_AndResetToDefaults()
        {
            Assert.That(SettingsRoundTrip.Check(() => C), Is.Empty);

            Assert.That(UiThread.Invoke(() => C.WindowTransparent), Is.False);
            Assert.That(UiThread.Invoke(() => C.WindowBackgroundColor), Is.EqualTo("#FF00FF"));
        }

        // The crash fix (919be36): changing the size before the window was ever opened used to Invoke on a window
        // without a handle.
        [Test]
        public void WindowSettings_ChangedBeforeTheWindowWasEverOpened_DoNotThrow()
        {
            Form window = Overlay.FreshWindow<AchievementListController>();
            UiThread.Invoke(() => C.UpdateAchievementList(Unlocked(1, 2), Locked(3, 4, 5), false));

            Assert.That((Action)(() => UiThread.Invoke(() =>
            {
                C.WindowSizeX = 500;
                C.WindowSizeY = 300;
                C.AutoScroll = !C.AutoScroll;
                C.WindowBackgroundColor = "#123456";
                C.WindowTransparent = true;
            })), Throws.Nothing);

            Assert.That(UiThread.Invoke(() => new Size(C.WindowSizeX, C.WindowSizeY)), Is.EqualTo(new Size(500, 300)));
            Assert.That(UiThread.Invoke(() => window.IsHandleCreated), Is.False, "the window was not opened by the setters");
        }

        // ---- Window ------------------------------------------------------------------------------------------------

        [Test, Category("Overlay")]
        public void Window_ShowsEveryAchievement_LockedOnesUnderALock()
        {
            Form window = Open(Unlocked(11, 12), Locked(13, 14, 15));

            int[] ids = { 11, 12, 13, 14, 15 };
            Assert.That(LockedFlags(window, ids, new[] { false, false, true, true, true }), Is.EqualTo(new[] { false, false, true, true, true }));
            Assert.That(Overlay.Eval<string>(window, Js.Attribute("#achievement-13-locked-image", "src")), Is.EqualTo(ra.Url + "/Badge/13_lock.png"));
            Assert.That(Overlay.Eval<string>(window, Js.Attribute("#achievement-11-image", "src")), Is.EqualTo(ra.Url + "/Badge/11.png"));
        }

        [Test, Category("Overlay")]
        public void UnlockWhileOpen_LiftsTheLock()
        {
            Form window = Open(Unlocked(21), Locked(22, 23));
            LockedFlags(window, new[] { 21, 22, 23 }, new[] { false, true, true });

            UiThread.Invoke(() => C.UpdateAchievementList(Unlocked(21, 22), Locked(23), false));

            Assert.That(Overlay.Await(window, Js.Hidden("#achievement-22-locked-image"), true), Is.True, "22 unlocked: its lock fades away");
            Assert.That(Overlay.Eval<bool>(window, Js.Hidden("#achievement-23-locked-image")), Is.False, "23 still locked");
            string[] all = { "achievement-21", "achievement-22", "achievement-23" };
            Assert.That(Ids(window, all), Is.EquivalentTo(all), "no duplicate badge for the unlock");
        }

        [Test, Category("Overlay")]
        public void NewGameWhileOpen_ReplacesTheList()
        {
            Form window = Open(Unlocked(31), Locked(32));

            UiThread.Invoke(() => C.UpdateAchievementList(Unlocked(41, 42), Locked(43), true));

            string[] next = { "achievement-41", "achievement-42", "achievement-43" };
            Assert.That(Ids(window, next), Is.EquivalentTo(next));
        }

        [Test, Category("Overlay")]
        public void SizeSetBeforeOpening_IsApplied_AndChangesWhileOpen()
        {
            UiThread.Invoke(() =>
            {
                C.WindowSizeX = 340;
                C.WindowSizeY = 272;
            });
            Form window = Open(Unlocked(51), Locked(52));

            Assert.That(UiThread.Run(async () => { await UiThread.WaitFor(() => window.ClientSize == new Size(340, 272)); return window.ClientSize; }), Is.EqualTo(new Size(340, 272)));
            Assert.That(Overlay.Await(window, Js.Style("#container", "width"), "340px"), Is.EqualTo("340px"));

            UiThread.Invoke(() => C.WindowSizeX = 408);

            Assert.That(UiThread.Invoke(() => window.ClientSize), Is.EqualTo(new Size(408, 272)));
            Assert.That(Overlay.Await(window, Js.Style("#container", "width"), "408px"), Is.EqualTo("408px"));
        }

        // ---- Transparency (#33/#36) --------------------------------------------------------------------------------

        [Test]
        public void SetWindowBackgroundColor_BeforeTheWebViewStarts() => Transparency.BeforeWebViewStarts<AchievementListWindow>();

        [Test, Category("Overlay")]
        public void Show_AppliesSavedTransparency_BeforeTheWindowIsVisible()
        {
            Form window = Transparency.ShowAppliesSavedTransparency<AchievementListController>(x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
            AssertDrawn(window, 9);
        }

        [Test, Category("Overlay")]
        public void Opaque_PaintsTheChosenColour_AndTogglesWhileOpen()
        {
            Form window = Transparency.OpaqueThenToggle<AchievementListController>(x => C.WindowBackgroundColor = x, x => C.WindowTransparent = x, () => C.Show(), () => C.IsOpen);
            AssertDrawn(window, 9);
        }
    }
}
