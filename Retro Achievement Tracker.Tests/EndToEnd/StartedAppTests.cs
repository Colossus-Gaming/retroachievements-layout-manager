using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using NUnit.Framework;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Retro_Achievement_Tracker.Tests.EndToEnd
{
    // One launch of the real app, tracking a game with two subsets; the fake doesn't change meanwhile. The launch is
    // shared because it costs several seconds, and that is safe: the first test ends tracking with the right key
    // (as a fresh Start would), and the others only look, or put back what they change (selected set, Transparent).
    [TestFixture, Category("EndToEnd"), NonParallelizable]
    public class StartedAppTests
    {
        private const string Snes = "Super Nintendo Entertainment System";
        private const string Polling = @"^Updating in \d+\.\.\.$";

        private FakeRa ra;
        private FakeGame smw;
        private AppSession app;
        private bool tracking;
        private int updateChecks;

        [OneTimeSetUp]
        public void Launch()
        {
            ra = new FakeRa();
            smw = ra.AddGame(228, "Super Mario World", 4, ("bonus", "Bonus Stars", 2), ("specialty", "Speedrun", 3));
            ra.Unlock(smw.Core.Achievements[0], atUtc: DateTime.UtcNow.AddDays(-3));
            ra.Unlock(smw.Subsets[0].Achievements[0], atUtc: DateTime.UtcNow.AddDays(-2));

            app = AppSession.Launch(ra);
            // The app checks for updates in its constructor; the call log is cleared before each Start.
            updateChecks = ra.CallsTo("/update.xml");
        }

        [OneTimeTearDown]
        public void Close()
        {
            app?.Dispose();
            ra.Dispose();
        }

        // Tracking with the right key, whether or not the first test got there.
        [SetUp]
        public void EnsureTracking()
        {
            if (tracking || TestContext.CurrentContext.Test.Name == nameof(WrongApiKey_ShowsThe401AndBacksOff_ThenStopFixStartRecovers))
                return;
            if (app.IsEnabled("stopButton"))
                app.Click("stopButton");
            // The fake logs refused requests too: only this Start's calls count.
            ra.ClearCalls();
            app.Start();
            app.TextUntil("autoPollingStatusLabel", x => Regex.IsMatch(x, Polling));
            tracking = true;
        }

        [Test, Order(0)]
        public void WrongApiKey_ShowsThe401AndBacksOff_ThenStopFixStartRecovers()
        {
            // Nothing to start, nothing to open, until both credentials are in.
            Assert.That(app.IsEnabled("startButton"), Is.False);
            Assert.That(app.IsEnabled("stopButton"), Is.False);
            Assert.That(app.IsEnabled("focusOpenWindowButton"), Is.False);

            app.Start("wrong-key");
            Assert.That(app.IsEnabled("startButton"), Is.False);
            Assert.That(app.IsEnabled("apiKeyTextBox"), Is.False);
            Assert.That(app.IsEnabled("focusOpenWindowButton"), Is.True);

            string status = app.TextUntil("autoPollingStatusLabel", x => x.Contains("Retrying in"));
            Match retry = Regex.Match(status, @"^RA API error 401\. Retrying in (\d+)\.\.\.$");
            Assert.That(retry.Success, Is.True, status);
            Assert.That(int.Parse(retry.Groups[1].Value), Is.GreaterThan(30), "backs off well past the 2 s poll interval");

            int calls = ra.Calls.Count;
            Thread.Sleep(3000);
            Assert.That(ra.Calls.Count, Is.EqualTo(calls), "no retry within the normal poll interval");
            Assert.That(app.Process.HasExited, Is.False);
            Assert.That(ra.Calls, Has.Some.Matches<string>(x => x.Contains("y=wrong-key")), "RA refused the key that was typed in");

            app.Click("stopButton");
            AppSession.Until(() => app.IsEnabled("startButton"), x => x, "Start to be enabled");
            Assert.That(app.IsEnabled("stopButton"), Is.False);
            Assert.That(app.IsEnabled("apiKeyTextBox"), Is.True);

            // As EnsureTracking does: the next test reads this Start's calls, not the refused ones.
            ra.ClearCalls();
            app.Start(FakeRa.ApiKey);
            app.TextUntil("autoPollingStatusLabel", x => Regex.IsMatch(x, Polling));
            app.SelectTab("Game Info");
            app.TextUntil("gameInfoTitleLabel", "Super Mario World (" + Snes + ")");
            tracking = true;
        }

        [Test, Order(1)]
        public void Start_PollsAndShowsTheGameAndTheUser()
        {
            Assert.That(app.Text("autoPollingStatusLabel"), Does.Match(Polling));
            Assert.That(app.IsEnabled("startButton"), Is.False);
            Assert.That(app.IsEnabled("usernameTextBox"), Is.False);

            app.SelectTab("Game Info");
            Assert.That(app.TextUntil("gameInfoTitleLabel", x => x.Length > 0), Is.EqualTo("Super Mario World (" + Snes + ")"));
            Assert.That(app.Text("gameInfoDeveloperLabel"), Is.EqualTo(smw.Developer));
            Assert.That(app.ReadFile("stream-labels/game-info/title.txt"), Is.EqualTo("Super Mario World"));

            app.SelectTab("User Info");
            Assert.That(app.TextUntil("userInfoUsernameLabel", x => x.Length > 0), Is.EqualTo(FakeRa.UserName));
            Assert.That(app.Text("userInfoPointsLabel"), Is.EqualTo("Hardcore Points: " + ra.Points + " points"));
            Assert.That(app.Text("userInfoRankLabel"), Is.EqualTo("Site Rank: " + ra.Rank));
            Assert.That(app.ReadFile("stream-labels/rich-presence.txt"), Is.Empty, "only fetched, so only written, while its window is open");

            // Everything came from the fake: the update check, the user (v2) and the game with every set.
            Assert.That(updateChecks, Is.EqualTo(1));
            Assert.That(ra.Calls, Has.Some.EqualTo("/v2/users/" + FakeRa.UserName));
            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.Zero, "v2 answered, so no v1 fallback");
            Assert.That(ra.Calls, Has.Some.Matches<string>(x => x.Contains("API_GetUserRecentlyPlayedGames") && x.Contains("y=" + FakeRa.ApiKey)));
            Assert.That(ra.Calls, Has.Some.Matches<string>(x => x.Contains("API_GetGameInfoAndUserProgress") && x.EndsWith("g=228")));
            Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("/v2/achievements"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("/player-achievements"), Is.EqualTo(2), "one per subset");
        }

        [Test, Order(2)]
        public void SetDropdown_ListsEverySet_AndShowsTheSelectedOne()
        {
            app.SelectTab("Game Info");
            app.TextUntil("gameInfoTitleLabel", x => x.Length > 0);
            Assert.That(app.FindShown("achievementSetComboBox"), Is.Not.Null, "a game with subsets shows the set dropdown");
            Assert.That(app.Items("achievementSetComboBox"), Is.EqualTo(new[] { "Core Set", "Bonus Set: Bonus Stars", "Specialty Set: Speedrun" }));
            Assert.That(app.SelectedItem("achievementSetComboBox"), Is.EqualTo("Core Set"));
            int gameFetches = GameFetches;

            try
            {
                app.SelectItem("achievementSetComboBox", "Bonus Set: Bonus Stars");
                app.TextUntil("gameInfoTitleLabel", "Super Mario World [Subset - Bonus Stars] (" + Snes + ")");
                app.FileUntil("stream-labels/game-info/title.txt", x => x == "Super Mario World [Subset - Bonus Stars]");
                app.FileUntil("stream-labels/game-info/achievements.txt", x => x == "1 / 2");
                AssertProgress(possible: "2", earned: "1");

                app.SelectTab("Game Info");
                app.SelectItem("achievementSetComboBox", "Specialty Set: Speedrun");
                app.TextUntil("gameInfoTitleLabel", "Super Mario World [Subset - Speedrun] (" + Snes + ")");
                AssertProgress(possible: "3", earned: null);
            }
            finally
            {
                app.SelectTab("Game Info");
                app.SelectItem("achievementSetComboBox", "Core Set");
            }

            app.TextUntil("gameInfoTitleLabel", "Super Mario World (" + Snes + ")");
            AssertProgress(possible: "4", earned: "1");
            Assert.That(GameFetches, Is.EqualTo(gameFetches), "switching sets is local: nothing is fetched again");
        }

        private int GameFetches => ra.CallsTo("API_GetGameInfoAndUserProgress") + ra.CallsTo("/v2/games/") + ra.CallsTo("/v2/achievements") + ra.CallsTo("/player-achievements");

        // The Progress tab: achievements in the set, and earned (hidden when none are).
        private void AssertProgress(string possible, string earned)
        {
            app.SelectTab("Progress");
            app.TextUntil("gameProgressAchievements1Label", possible);
            if (earned == null)
            {
                Assert.That(app.TextUntil("gameProgressCompletedLabel", x => x.Length > 0), Is.EqualTo("0% complete"));
                Assert.That(app.FindShown("gameProgressAchievements2Label"), Is.Null);
            }
            else
            {
                app.TextUntil("gameProgressAchievements2Label", earned);
            }
        }

        [Test, Order(3)]
        public void SubsetAlertTab_HasItsOwnStyle_AndPlaysTheLatestSubsetUnlockInTheAlertsWindow()
        {
            app.SelectTab("Alerts");
            app.SelectTab("Subset", "alertTabControl");

            Assert.That(app.IsChecked("alertsSubsetEnableCheckbox"), Is.False, "off by default");
            Assert.That(app.IsEnabled("alertsPlaySubsetButton"), Is.False, "Play only while the style is on");
            Assert.That(app.Find("alertsSubsetTitleColorPictureBox"), Is.Not.Null);
            Assert.That(app.IsChecked("alertsCustomSubsetEnableCheckbox"), Is.False);
            Assert.That(app.Find("alertsSelectCustomSubsetFileButton").Name, Is.EqualTo("File"));

            app.Toggle("alertsSubsetEnableCheckbox", true);
            try
            {
                AppSession.Until(() => app.IsEnabled("alertsPlaySubsetButton"), x => x, "Play to be enabled");

                // Play queues the alert for the Alerts window: open it, and let its page (WebView2) load first.
                app.Click("alertsOpenWindowButton");
                AutomationElement alerts = app.WaitForWindow("AlertsWindow");
                Assert.That(alerts.Name, Is.EqualTo("RA Tracker - Alerts"));
                AppSession.Until(() => alerts.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text).And(cf.ByName("Achievement"))), x => x != null, "the Alerts window's page");

                FakeAchievement latest = smw.Subsets[0].Achievements[0];
                app.Click("alertsPlaySubsetButton");

                app.FileUntil("stream-labels/alerts/title.txt", x => x == latest.Title);
                AppSession.Until(() => alerts.FindFirstDescendant(cf => cf.ByName(latest.Title)), x => x != null, "the Alerts window to show " + latest.Title);
                Assert.That(app.Process.HasExited, Is.False);
            }
            finally
            {
                app.Toggle("alertsSubsetEnableCheckbox", false);
            }
            AppSession.Until(() => app.IsEnabled("alertsPlaySubsetButton"), x => !x, "Play to be disabled again");
        }

        [Test, Order(4)]
        public void OpenWindowButtons_OpenOverlays_WhoseTransparentOptionToggles()
        {
            app.SelectTab("Game Info");
            app.Click("gameInfoOpenWindowButton");
            Assert.That(app.WaitForWindow("GameInfoWindow").Name, Is.EqualTo("RA Tracker - Game Info"));
            ToggleTransparentTwice("gameInfoBackgroundTransparentCheckBox", "GameInfoWindow");

            app.SelectTab("User Info");
            app.Click("richPresenceOpenWindowButton");
            Assert.That(app.WaitForWindow("RichPresenceWindow").Name, Is.EqualTo("RA Tracker - Rich Presence"));
            Assert.That((Func<string>)(() => app.ReadFile("stream-labels/rich-presence.txt")), Is.EqualTo(ra.RichPresence).After(10).Seconds.PollEvery(200).MilliSeconds);
            ToggleTransparentTwice("richPresenceBackgroundTransparentCheckBox", "RichPresenceWindow");
        }

        private void ToggleTransparentTwice(string checkBox, string window)
        {
            bool before = app.IsChecked(checkBox);
            app.Toggle(checkBox, !before);
            app.Toggle(checkBox, before);

            Assert.That(app.Process.HasExited, Is.False);
            AutomationElement[] windows = app.TopWindows();
            Assert.That(windows.Select(x => x.AutomationId), Has.Member(window));
            Assert.That(app.ErrorDialogs(), Is.Empty, "no error dialog");
        }
    }
}
