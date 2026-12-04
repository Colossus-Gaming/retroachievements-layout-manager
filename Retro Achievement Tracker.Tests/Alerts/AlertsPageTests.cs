using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Alerts
{
    // The real Alerts window: AlertsController drives alerts-window.html in WebView2, and the tests read the DOM.
    // Alerts play their real videos; a test fast-forwards one so the queue moves on in a second or two.
    [TestFixture]
    [Category("Overlay")]
    public class AlertsPageTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        // Exceptions thrown on the UI thread (async void alert loop, page callbacks) land here instead of a dialog.
        private static readonly List<Exception> uiErrors = new List<Exception>();

        private FakeRa ra;
        private int nextId = 1;
        private string videos;

        private static AlertsController Alerts => AlertsController.Instance;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            ra = new FakeRa();
            UiThread.Invoke(() =>
            {
                Application.ThreadException += (s, e) => { lock (uiErrors) uiErrors.Add(e.Exception); };
                return AlertsController.Instance;
            });
        }

        [OneTimeTearDown]
        public void OneTimeTearDown() => ra.Dispose();

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            lock (uiErrors)
                uiErrors.Clear();

            videos = Path.Combine(TestEnvironment.WorkDir, "alert videos", Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(videos);

            try
            {
                UiThread.Run(async () =>
                {
                    // The singleton remembers the last alert's style across windows; start each test from core.
                    SetField("AppliedSubsetStyle", false);
                    SetField("AppliedCustomMastery", false);

                    Alerts.Show();
                    if (!await UiThread.WaitFor(() => Alerts.IsOpen, 45000))
                        throw new TimeoutException("The alerts page never finished navigating.");
                });

                Assert.That(WaitForJs("typeof achievementElement !== 'undefined' && achievementElement !== null", 30000), Is.True, "page variables assigned");
                Assume.That(Js<bool>("typeof $ === 'function'"), Is.True, "the page loads jQuery from ajax.googleapis.com, so it needs network access");
            }
            catch
            {
                // NUnit skips TearDown when SetUp throws (an Assume too), and the next fixtures need the window closed.
                CloseWindow();
                throw;
            }
        }

        [TearDown]
        public void TearDown()
        {
            CloseWindow();
            TestEnvironment.ResetSettings();

            lock (uiErrors)
                Assert.That(uiErrors.Select(x => x.ToString()), Is.Empty, "exceptions on the UI thread");
        }

        private static void CloseWindow()
        {
            UiThread.Run(async () =>
            {
                // Drop what is queued and end the alert in flight, so its loop never touches the closed window.
                ConcurrentQueue<NotificationRequest> queue = GetField<ConcurrentQueue<NotificationRequest>>("NotificationRequests");
                while (queue.TryDequeue(out _)) { }

                if (Playing)
                {
                    SetField("AnimationInPlayed", true);
                    SetField("AnimationOutPlayed", true);
                    Alerts.SetIsPlaying(false);
                    await UiThread.WaitFor(() => !Playing, 5000);
                }

                Alerts.Close();
                await UiThread.WaitFor(() => !Alerts.IsOpen, 5000);
            });
        }

        // ---- Helpers ---------------------------------------------------------------------------------------------

        private static T GetField<T>(string name) => (T)typeof(AlertsController).GetField(name, Private).GetValue(Alerts);

        private static void SetField(string name, object value) => typeof(AlertsController).GetField(name, Private).SetValue(Alerts, value);

        // An alert is in flight (the controller's notification loop runs).
        private static bool Playing => GetField<Stopwatch>("NotificationsStopwatch").IsRunning;

        private static AlertsWindow Window => (AlertsWindow)typeof(AlertsController).GetField("AlertsWindow", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        private static WebView2 WebView => (WebView2)typeof(AlertsWindow).GetField("webView21", Private).GetValue(Window);

        private static T Js<T>(string script) => UiThread.Run(async () => JsonConvert.DeserializeObject<T>(await WebView.ExecuteScriptAsync(script)));

        private static void Run(string script) => UiThread.Run(() => WebView.ExecuteScriptAsync(script));

        private static bool WaitForJs(string condition, int timeoutMs = 15000) => UiThread.Run(async () =>
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (await WebView.ExecuteScriptAsync("!!(" + condition + ")") != "true")
            {
                if (DateTime.UtcNow > deadline)
                    return false;
                await Task.Delay(50);
            }
            return true;
        });

        private static bool WaitFor(Func<bool> condition, int timeoutMs = 15000) => UiThread.Run(() => UiThread.WaitFor(condition, timeoutMs));

        private static string Quote(string text) => JsonConvert.SerializeObject(text);

        private Achievement Cheevo(string title, string setType = "core", int points = 10)
        {
            int id = nextId++;
            return new Achievement
            {
                Id = id,
                Title = title,
                Description = title + " description",
                Points = points,
                BadgeUri = ra.Url + "/Badge/" + id + ".png",
                SetType = setType,
                SetTitle = setType == "core" ? null : "Bonus Stars",
                DateEarned = DateTime.Now
            };
        }

        private static void Enqueue(params Achievement[] achievements) => UiThread.Invoke(() => Alerts.EnqueueAchievementNotifications(achievements.ToList()));

        private static string Title => Js<string>("achievementTitleElement.textContent");

        // The achievement alert with this title is on: its text is in and its video plays.
        private static void AssertShows(string title)
        {
            Assert.That(WaitForJs("achievementTitleElement.textContent === " + Quote(title) + " && achievementVideoElement.currentTime > 0"), Is.True,
                "expected \"" + title + "\" playing, the page shows \"" + Title + "\"");
        }

        private static bool Subset => Js<bool>("achievementElement.classList.contains('subset')");

        // Plays the rest of the video at 4x; it ends, and the controller finishes the alert as usual. Not a seek: a
        // seek past what is buffered leaves the video paused for good, and much faster than 4x the page zeroes the
        // video's time (0.2 s after it ends) before the controller has slid the alert in and out.
        private static void FastForward(string video = "achievementVideoElement")
        {
            Assert.That(WaitForJs(video + ".currentTime > 0"), Is.True, video + " never played");
            Run(video + ".playbackRate = 4;");
        }

        private static void AssertIdle()
        {
            Assert.That(WaitFor(() => !Playing), Is.True, "the last alert never finished");
            Assert.That(WaitForJs("achievementVideoElement.style.display === 'none' && masteryVideoElement.style.display === 'none'"), Is.True, "videos hidden");
        }

        private string CopyVideo(string name)
        {
            string path = Path.Combine(videos, name);
            File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "video", "achievement-notification.webm"), path);
            return path;
        }

        // Turning a custom video on maps its folder and reloads the page; waits for the reloaded page.
        private static void Reloading(Action change)
        {
            Run("window.beforeReload = true;");
            UiThread.Invoke(change);
            Assert.That(WaitForJs("typeof window.beforeReload === 'undefined' && typeof achievementElement !== 'undefined' && achievementElement !== null", 30000), Is.True, "page reloaded");
        }

        // The achievement video's src, left, top, and width in px against its natural width, once its metadata is in.
        private static (string src, string left, string top, string width, double natural) AchievementVideo()
        {
            Assert.That(WaitForJs("achievementVideoElement.readyState >= 1 && achievementVideoElement.videoWidth > 0"), Is.True,
                "video metadata never loaded: " + Js<string>("achievementVideoElement.src"));
            return (Js<string>("achievementVideoElement.getAttribute('src')"), Js<string>("achievementVideoElement.style.left"), Js<string>("achievementVideoElement.style.top"),
                Js<string>("achievementVideoElement.style.width"), Js<double>("achievementVideoElement.videoWidth"));
        }

        private static string Px(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px";

        // ---- Achievement and mastery alerts ----------------------------------------------------------------------

        [Test]
        public void CoreAlert_ShowsTitleDescriptionPointsAndBadge_WithTheDefaultVideo()
        {
            Achievement achievement = Cheevo("Got the cape", points: 25);

            Enqueue(achievement);

            AssertShows("Got the cape");
            Assert.That(Js<string>("achievementDescriptionElement.textContent"), Is.EqualTo("Got the cape description"));
            Assert.That(Js<string>("achievementPointsElement.textContent"), Is.EqualTo("25"));
            Assert.That(Js<string>("document.getElementById('achievement-badge').src"), Is.EqualTo(achievement.BadgeUri));
            Assert.That(WaitForJs("document.getElementById('achievement-badge').naturalWidth === 1"), Is.True, "badge loaded");
            Assert.That(Subset, Is.False);

            (string src, string left, string top, string width, double _) = AchievementVideo();
            Assert.That(src, Is.EqualTo("https://appassets.video/achievement-notification.webm"));
            Assert.That((left, top, width), Is.EqualTo(("-25px", "5px", "1028px")));

            FastForward();
            AssertIdle();
        }

        [Test]
        public void MasteryAlert_ShowsTheGame()
        {
            GameInfo game = new GameInfo
            {
                Id = 228,
                Title = "Super Mario World [Subset - Bonus Stars]",
                BadgeUri = ra.Url + "/Images/set-1.png",
                Achievements = new List<Achievement> { Cheevo("A", points: 5), Cheevo("B", points: 7) }
            };

            UiThread.Invoke(() => Alerts.EnqueueMasteryNotification(game));

            Assert.That(WaitForJs("masteryTitleElement.textContent === " + Quote(game.Title) + " && masteryVideoElement.currentTime > 0"), Is.True,
                "mastery shows " + Js<string>("masteryTitleElement.textContent"));
            Assert.That(Js<string>("masteryAchievementsElement.textContent"), Is.EqualTo("Cheevos:2"));
            Assert.That(Js<string>("masteryPointsElement.textContent"), Is.EqualTo("Points:12"));
            Assert.That(Js<string>("document.getElementById('mastery-badge').src"), Is.EqualTo(game.BadgeUri));
            Assert.That(Js<string>("masteryVideoElement.getAttribute('src')"), Is.EqualTo("https://appassets.video/mastery-notification.webm"));

            FastForward("masteryVideoElement");
            AssertIdle();
        }

        [Test]
        public void Queue_PlaysAlertsInOrder_OneAtATime_ThenTheMastery()
        {
            UiThread.Invoke(() =>
            {
                Alerts.SubsetAlertEnabled = true;
                Alerts.SubsetTitleColor = "#123456";
            });
            GameInfo game = new GameInfo { Id = 228, Title = "Super Mario World", Achievements = new List<Achievement> { Cheevo("X") } };

            Enqueue(Cheevo("First"), Cheevo("Second", "bonus"), Cheevo("Third"));
            UiThread.Invoke(() => Alerts.EnqueueMasteryNotification(game));

            AssertShows("First");
            Assert.That(Subset, Is.False);
            FastForward();

            AssertShows("Second");
            Assert.That(Subset, Is.True, "a subset alert gets the subset style");
            FastForward();

            AssertShows("Third");
            Assert.That(Subset, Is.False, "the core alert after it clears the subset style");
            FastForward();

            Assert.That(WaitForJs("masteryTitleElement.textContent === 'Super Mario World' && masteryVideoElement.currentTime > 0"), Is.True, "the mastery plays last");
            FastForward("masteryVideoElement");

            AssertIdle();
            Assert.That(GetField<ConcurrentQueue<NotificationRequest>>("NotificationRequests"), Is.Empty);
        }

        // ---- Subset style ----------------------------------------------------------------------------------------

        [Test]
        public void SubsetAlert_StyleOn_ColoursTheTitle()
        {
            UiThread.Invoke(() =>
            {
                Alerts.SubsetAlertEnabled = true;
                Alerts.SubsetTitleColor = "#123456";
            });

            Enqueue(Cheevo("Bonus star", "bonus", 3));

            AssertShows("Bonus star");
            Assert.That(Subset, Is.True);
            Assert.That(Js<string>("achievementElement.style.getPropertyValue('--subset-color')").Trim(), Is.EqualTo("#123456"));
            Assert.That(Js<string>("getComputedStyle(achievementTitleElement).color"), Is.EqualTo("rgb(18, 52, 86)"), "the subset colour beats the title's own");
            Assert.That(Js<string>("getComputedStyle(achievementDescriptionElement).color"), Is.Not.EqualTo("rgb(18, 52, 86)"), "only the title");
            Assert.That(Js<string>("achievementDescriptionElement.textContent"), Is.EqualTo("Bonus star description"));
            Assert.That(Js<string>("achievementPointsElement.textContent"), Is.EqualTo("3"));
            Assert.That(GetField<bool>("AppliedSubsetStyle"), Is.True);
        }

        [Test]
        public void SubsetAlert_StyleOff_LooksLikeACoreAlert()
        {
            UiThread.Invoke(() => Alerts.SubsetTitleColor = "#123456");

            Enqueue(Cheevo("Bonus star", "specialty"));

            AssertShows("Bonus star");
            Assert.That(Subset, Is.False);
            Assert.That(Js<string>("getComputedStyle(achievementTitleElement).color"), Is.EqualTo("rgb(0, 0, 0)"), "the simple font colour");
            Assert.That(GetField<bool>("AppliedSubsetStyle"), Is.False);
        }

        [Test]
        public void SubsetTitleColour_ChangedWhileShowing_RecoloursTheTitle()
        {
            UiThread.Invoke(() => Alerts.SubsetAlertEnabled = true);
            Enqueue(Cheevo("Bonus star", "bonus"));
            AssertShows("Bonus star");

            UiThread.Invoke(() => Alerts.SubsetTitleColor = "#00FF00");

            Assert.That(WaitForJs("getComputedStyle(achievementTitleElement).color === 'rgb(0, 255, 0)'"), Is.True, Js<string>("getComputedStyle(achievementTitleElement).color"));
        }

        // ---- Custom videos ---------------------------------------------------------------------------------------

        [Test]
        public void CoreCustomVideo_FilePositionAndScaleReachThePage()
        {
            string file = CopyVideo("my #core.webm");
            UiThread.Invoke(() =>
            {
                Alerts.CustomAchievementX = 12;
                Alerts.CustomAchievementY = 34;
                Alerts.CustomAchievementScale = 0.5m;
                Alerts.CustomAchievementInTime = 0;
                Alerts.CustomAchievementOutTime = 100;
                Alerts.CustomAchievementInSpeed = 50;
                Alerts.CustomAchievementOutSpeed = 50;
                Alerts.CustomAchievementFile = file;
            });
            Reloading(() => Alerts.CustomAchievementEnabled = true);

            (string src, string left, string top, string width, double natural) = AchievementVideo();
            Assert.That(src, Is.EqualTo("https://appassets.customachievement/my%20%23core.webm"), "the name is escaped");
            Assert.That((left, top), Is.EqualTo(("12px", "34px")));
            Assert.That(WaitForJs("achievementVideoElement.style.width === " + Quote(Px(natural * 0.5))), Is.True, "scaled from its own width, is " + width);

            Enqueue(Cheevo("Custom core"));
            AssertShows("Custom core");
            Assert.That(Js<string>("achievementVideoElement.getAttribute('src')"), Is.EqualTo(src));
            FastForward();
            AssertIdle();
        }

        [Test]
        public void SubsetCustomVideo_PlaysForSubsetAlerts_AndCoreAlertsGoBackToTheirs()
        {
            string core = CopyVideo("core.webm");
            string subset = CopyVideo("subset.webm");
            UiThread.Invoke(() =>
            {
                Alerts.CustomAchievementX = 12;
                Alerts.CustomAchievementY = 34;
                Alerts.CustomAchievementScale = 0.5m;
                Alerts.CustomAchievementFile = core;
                Alerts.SubsetAlertEnabled = true;
                Alerts.SubsetTitleColor = "#123456";
                Alerts.CustomSubsetX = 56;
                Alerts.CustomSubsetY = 78;
                Alerts.CustomSubsetScale = 0.25m;
                Alerts.CustomSubsetFile = subset;
            });
            Reloading(() => Alerts.CustomAchievementEnabled = true);
            Reloading(() => Alerts.CustomSubsetEnabled = true);

            Enqueue(Cheevo("Subset one", "bonus"), Cheevo("Core one"));

            AssertShows("Subset one");
            (string src, string left, string top, string _, double natural) = AchievementVideo();
            Assert.That(src, Is.EqualTo("https://appassets.customsubset/subset.webm"));
            Assert.That((left, top), Is.EqualTo(("56px", "78px")));
            Assert.That(WaitForJs("achievementVideoElement.style.width === " + Quote(Px(natural * 0.25))), Is.True, Js<string>("achievementVideoElement.style.width"));
            Assert.That(Subset, Is.True);
            FastForward();

            AssertShows("Core one");
            (src, left, top, _, natural) = AchievementVideo();
            Assert.That(src, Is.EqualTo("https://appassets.customachievement/core.webm"));
            Assert.That((left, top), Is.EqualTo(("12px", "34px")));
            Assert.That(WaitForJs("achievementVideoElement.style.width === " + Quote(Px(natural * 0.5))), Is.True, Js<string>("achievementVideoElement.style.width"));
            Assert.That(Subset, Is.False);
        }

        [Test]
        public void SubsetAlert_WithoutItsOwnVideo_UsesTheDefaultVideo_NotTheCoreCustomOne()
        {
            string core = CopyVideo("core.webm");
            UiThread.Invoke(() =>
            {
                Alerts.CustomAchievementScale = 0.5m;
                Alerts.CustomAchievementFile = core;
                Alerts.SubsetAlertEnabled = true;
            });
            Reloading(() => Alerts.CustomAchievementEnabled = true);

            Enqueue(Cheevo("Subset one", "bonus"));

            AssertShows("Subset one");
            (string src, string left, string top, string width, double _) = AchievementVideo();
            Assert.That(src, Is.EqualTo("https://appassets.video/achievement-notification.webm"));
            Assert.That((left, top, width), Is.EqualTo(("-25px", "5px", "1028px")), "a fixed width again, not the core video's scale");
            Assert.That(Subset, Is.True);
        }

        // ---- Edit mode and the watchdog --------------------------------------------------------------------------

        [Test]
        public void EditMode_HoldsTheQueue_UntilItEnds()
        {
            Enqueue(Cheevo("First"), Cheevo("Second"));
            AssertShows("First");

            UiThread.Invoke(() => Alerts.EnableAchievementEdit());
            Assert.That(WaitForJs("achievementVideoElement.controls === true"), Is.True, "edit mode shows the video controls");

            FastForward();
            Assert.That(WaitFor(() => !Playing), Is.True, "the first alert finished");
            // A finished alert restarts the queue 0.5 s later; in edit mode it must not.
            UiThread.Run(() => Task.Delay(1500));
            Assert.That(Title, Is.EqualTo("First"), "nothing plays while editing");

            UiThread.Invoke(() => Alerts.DisableAchievementEdit());

            Assert.That(Js<bool>("achievementVideoElement.controls"), Is.False);
            AssertShows("Second");
        }

        [Test]
        public void StalledVideo_WatchdogMovesTheQueueOn()
        {
            string broken = Path.Combine(videos, "broken.webm");
            File.WriteAllText(broken, "not a video");
            UiThread.Invoke(() => Alerts.CustomAchievementFile = broken);
            Reloading(() => Alerts.CustomAchievementEnabled = true);

            Enqueue(Cheevo("Stuck"), Cheevo("Next"));

            Assert.That(WaitForJs("achievementTitleElement.textContent === 'Stuck'"), Is.True);
            Assert.That(Js<double>("achievementVideoElement.currentTime"), Is.Zero, "the video can't play");

            Assert.That(WaitForJs("achievementTitleElement.textContent === 'Next'", 25000), Is.True, "15 s without progress ends the alert");
        }

        // ---- Window background (MediaHelper) ---------------------------------------------------------------------

        [Test]
        public void Transparent_KeysTheFormAndClearsThePage()
        {
            UiThread.Invoke(() => Alerts.WindowTransparent = true);

            Assert.That(WaitForJs("document.body.style.backgroundColor === 'transparent'"), Is.True, Js<string>("document.body.style.backgroundColor"));
            (int back, int key, int webView) = UiThread.Invoke(() => (Window.BackColor.ToArgb(), Window.TransparencyKey.ToArgb(), WebView.DefaultBackgroundColor.A));
            Assert.That(back, Is.EqualTo(Color.FromArgb(1, 0, 1).ToArgb()));
            Assert.That(key, Is.EqualTo(Color.FromArgb(1, 0, 1).ToArgb()));
            Assert.That(webView, Is.Zero);
        }

        [Test]
        public void Opaque_PaintsTheChosenColour_WithoutAKey()
        {
            UiThread.Invoke(() => Alerts.WindowTransparent = true);
            UiThread.Invoke(() =>
            {
                Alerts.WindowTransparent = false;
                Alerts.WindowBackgroundColor = "#00FF00";
            });

            Assert.That(WaitForJs("document.body.style.backgroundColor === 'rgb(0, 255, 0)'"), Is.True, Js<string>("document.body.style.backgroundColor"));
            Color key = UiThread.Invoke(() => Window.TransparencyKey);
            Assert.That(key, Is.EqualTo(Color.Empty));
        }
    }
}
