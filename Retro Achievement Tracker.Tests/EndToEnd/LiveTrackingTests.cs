using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Retro_Achievement_Tracker.Tests.Support;
using System.Linq;

namespace Retro_Achievement_Tracker.Tests.EndToEnd
{
    // The real app, launched fresh for each test, while the fake changes under it: unlocks, game switches.
    [TestFixture, Category("EndToEnd"), NonParallelizable]
    public class LiveTrackingTests
    {
        private const string Snes = "Super Nintendo Entertainment System";

        private FakeRa ra;

        [SetUp]
        public void SetUp() => ra = new FakeRa();

        [TearDown]
        public void TearDown() => ra.Dispose();

        [Test]
        public void Unlocks_WriteTheAlertLabels_AndCompletingASubsetWritesItsMastery()
        {
            FakeGame smw = ra.AddGame(228, "Super Mario World", 3, ("bonus", "Bonus Stars", 2));
            FakeAchievement bonus1 = smw.Subsets[0].Achievements[0], bonus2 = smw.Subsets[0].Achievements[1], core = smw.Core.Achievements[0];

            using (AppSession app = AppSession.Launch(ra))
            {
                app.Start();
                app.SelectTab("Game Info");
                app.TextUntil("gameInfoTitleLabel", "Super Mario World (" + Snes + ")");

                ra.Unlock(bonus1);
                app.FileUntil("stream-labels/alerts/title.txt", x => x == bonus1.Title);
                string alert = app.FileUntil("stream-labels/alerts/data.json", x => x.Contains(bonus1.Title));
                Assert.That(JObject.Parse(alert)["setTitle"].ToString(), Is.EqualTo("Bonus Stars"));

                // The set's last achievement: its alert, then the set's mastery (the game seen through that set).
                ra.Unlock(bonus2);
                app.FileUntil("stream-labels/alerts/title.txt", x => x == bonus2.Title);
                string mastery = app.FileUntil("stream-labels/alerts/data.json", x => x.Contains("[Subset - "));
                Assert.That(JObject.Parse(mastery)["title"].ToString(), Is.EqualTo("Super Mario World [Subset - Bonus Stars]"));

                ra.Unlock(core);
                app.FileUntil("stream-labels/alerts/title.txt", x => x == core.Title);
                string progress = app.FileUntil("game-progress/228.json", x => x.Contains("\"" + core.Id + "\""));
                Assert.That(JObject.Parse(progress).Properties().Select(x => x.Name), Is.EqualTo(new[] { core.Id.ToString() }), "the progress file is the core set's");

                // Unlocks were read from the recent-unlocks call; the game was loaded once.
                Assert.That(ra.CallsTo("API_GetUserRecentAchievements"), Is.GreaterThanOrEqualTo(3));
                Assert.That(ra.CallsTo("API_GetGameInfoAndUserProgress"), Is.EqualTo(1));
            }
        }

        [Test]
        public void GameSwitch_UpdatesTheTitle_AndRepopulatesOrHidesTheSetDropdown()
        {
            ra.AddGame(1, "Core Only Game", 3);
            ra.AddGame(228, "Super Mario World", 2, ("bonus", "Bonus Stars", 1), ("specialty", "Speedrun", 1));
            ra.AddGame(3, "Kirby Super Star", 2, ("bonus", "Kirby Extras", 1));

            using (AppSession app = AppSession.Launch(ra))
            {
                app.Start();
                app.SelectTab("Game Info");
                app.TextUntil("gameInfoTitleLabel", "Core Only Game (" + Snes + ")");
                Assert.That(app.FindShown("achievementSetComboBox"), Is.Null, "a core-only game has no set dropdown");

                ra.CurrentGameId = 228;
                app.TextUntil("gameInfoTitleLabel", "Super Mario World (" + Snes + ")");
                AppSession.Until(() => app.FindShown("achievementSetComboBox"), x => x != null, "the set dropdown to show");
                Assert.That(app.Items("achievementSetComboBox"), Is.EqualTo(new[] { "Core Set", "Bonus Set: Bonus Stars", "Specialty Set: Speedrun" }));
                app.SelectItem("achievementSetComboBox", "Bonus Set: Bonus Stars");
                app.TextUntil("gameInfoTitleLabel", "Super Mario World [Subset - Bonus Stars] (" + Snes + ")");

                // A new game starts on its core set, whichever set the last one showed.
                ra.CurrentGameId = 3;
                app.TextUntil("gameInfoTitleLabel", "Kirby Super Star (" + Snes + ")");
                Assert.That(app.Items("achievementSetComboBox"), Is.EqualTo(new[] { "Core Set", "Bonus Set: Kirby Extras" }));
                Assert.That(app.SelectedItem("achievementSetComboBox"), Is.EqualTo("Core Set"));

                ra.CurrentGameId = 1;
                app.TextUntil("gameInfoTitleLabel", "Core Only Game (" + Snes + ")");
                AppSession.Until(() => app.FindShown("achievementSetComboBox"), x => x == null, "the set dropdown to hide");

                Assert.That(ra.Calls.Where(x => x.Contains("API_GetGameInfoAndUserProgress")).Select(x => x.Substring(x.LastIndexOf("g=") + 2)), Is.EqualTo(new[] { "1", "228", "3", "1" }));
                Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(1));
                Assert.That(ra.CallsTo("/v2/games/3"), Is.EqualTo(1));

                Assert.That(app.Close(), Is.True, "closing the main window ends the process");
            }
        }
    }
}
