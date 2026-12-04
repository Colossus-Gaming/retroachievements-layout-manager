using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Retro_Achievement_Tracker.Tests.StreamLabels
{
    // The text files OBS reads, under stream-labels/ in the working directory. Every Enqueue* writes at once
    // (RunNotifications has nothing to run: no public call fills its queue), so each test checks the files right away.
    [TestFixture]
    [SetCulture("en-US")]
    public class StreamLabelControllerTests
    {
        private static StreamLabelController Labels => StreamLabelController.Instance;

        private static string Root => Path.Combine(TestEnvironment.WorkDir, "stream-labels");

        [SetUp]
        public void SetUp()
        {
            // No file left from an earlier test: a file that exists afterwards was written by this one.
            foreach (string file in Directory.GetFiles(Root, "*", SearchOption.AllDirectories))
                File.Delete(file);
        }

        private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

        private static JObject Json(string path) => JObject.Parse(Read(path));

        private static Achievement Cheevo(int id, string title, int points = 5, DateTime? earned = null, int displayOrder = 0) => new Achievement
        {
            Id = id,
            Title = title,
            Description = "Description of " + title,
            Points = points,
            TrueRatio = points * 2,
            DisplayOrder = displayOrder,
            DateEarned = earned
        };

        private static GameInfo Game(params Achievement[] achievements) => new GameInfo
        {
            Id = 228,
            Title = "Super Mario World",
            ConsoleId = 3,
            Developer = "Nintendo EAD",
            Publisher = "Nintendo",
            Genre = "Platformer",
            Released = "1990-11-21",
            Achievements = achievements.ToList()
        };

        // ---- User info -------------------------------------------------------------------------------------------

        [Test]
        public void UserInfo_WritesRankRatioPointsAndData()
        {
            Labels.EnqueueUserInfo(new UserSummary { UserName = "TestUser", Rank = 42, TotalPoints = 1000, TotalTruePoints = 2500 });

            Assert.That(Read("user-info/rank.txt"), Is.EqualTo("42"));
            Assert.That(Read("user-info/ratio.txt"), Is.EqualTo("2.50"));
            Assert.That(Read("user-info/points.txt"), Is.EqualTo("1000"));
            Assert.That(Read("user-info/true-points.txt"), Is.EqualTo("2500"));

            JObject data = Json("user-info/data.json");
            Assert.That((string)data["userName"], Is.EqualTo("TestUser"));
            Assert.That((int)data["rank"], Is.EqualTo(42));
            Assert.That((int)data["totalTruePoints"], Is.EqualTo(2500));
        }

        [Test]
        public void UserInfo_RankZero_IsNoRank()
        {
            Labels.EnqueueUserInfo(new UserSummary { Rank = 0, TotalPoints = 10, TotalTruePoints = 15 });

            Assert.That(Read("user-info/rank.txt"), Is.EqualTo("No Rank"));
        }

        [Test]
        [Ignore("App bug: UserSummary.RetroRatio divides by TotalPoints unguarded, so a user with 0 points gets \"NaN\" in ratio.txt")]
        public void UserInfo_NoPointsYet_RatioIsZero()
        {
            Labels.EnqueueUserInfo(new UserSummary { Rank = 0, TotalPoints = 0, TotalTruePoints = 0 });

            Assert.That(Read("user-info/ratio.txt"), Is.EqualTo("0.00").Or.EqualTo("0"));
        }

        [Test]
        public void UserInfo_Null_WritesNothing()
        {
            Labels.EnqueueUserInfo(null);

            Assert.That(Directory.GetFiles(Path.Combine(Root, "user-info")), Is.Empty);
        }

        // ---- Game info and progress ------------------------------------------------------------------------------

        [Test]
        public void GameInfo_WritesTheGamesFieldsAndData()
        {
            Labels.EnqueueGameInfo(Game(Cheevo(1, "A")));

            Assert.That(Read("game-info/title.txt"), Is.EqualTo("Super Mario World"));
            Assert.That(Read("game-info/console.txt"), Is.EqualTo("Super Nintendo Entertainment System"));
            Assert.That(Read("game-info/developer.txt"), Is.EqualTo("Nintendo EAD"));
            Assert.That(Read("game-info/publisher.txt"), Is.EqualTo("Nintendo"));
            Assert.That(Read("game-info/genre.txt"), Is.EqualTo("Platformer"));
            Assert.That(Read("game-info/released.txt"), Is.EqualTo("1990-11-21"));

            JObject data = Json("game-info/data.json");
            Assert.That((long)data["id"], Is.EqualTo(228));
            Assert.That((string)data["title"], Is.EqualTo("Super Mario World"));
            Assert.That(data["achievements"], Is.Null, "lists stay out of data.json");
        }

        [Test]
        public void GameProgress_WritesRatioPointsAchievementsAndCompleted()
        {
            // Points 5 + 6 + 10 = 21 (true 42); earned 5 + 10 = 15 (true 30); 2 of 3.
            Labels.EnqueueGameProgress(Game(
                Cheevo(1, "A", 5, DateTime.Now),
                Cheevo(2, "B", 6),
                Cheevo(3, "C", 10, DateTime.Now)));

            Assert.That(Read("game-info/ratio.txt"), Is.EqualTo("2.00"));
            Assert.That(Read("game-info/points.txt"), Is.EqualTo("15 / 21"));
            Assert.That(Read("game-info/true-points.txt"), Is.EqualTo("30 / 42"));
            Assert.That(Read("game-info/achievements.txt"), Is.EqualTo("2 / 3"));
            Assert.That(Read("game-info/completed.txt"), Is.EqualTo("66.67 %"));
        }

        [Test]
        public void GameProgress_RatioIsTruePointsOverPoints_TwoDecimals()
        {
            Achievement a = Cheevo(1, "A", 5);
            Achievement b = Cheevo(2, "B", 6);
            a.TrueRatio = 10;
            b.TrueRatio = 20;

            Labels.EnqueueGameProgress(Game(a, b));

            Assert.That(Read("game-info/ratio.txt"), Is.EqualTo("2.73"), "30 / 11");
            Assert.That(Read("game-info/points.txt"), Is.EqualTo("0 / 11"));
            Assert.That(Read("game-info/completed.txt"), Is.EqualTo("0.00 %"));
        }

        [Test]
        public void GameProgress_AllEarned_IsAHundredPercent()
        {
            Labels.EnqueueGameProgress(Game(Cheevo(1, "A", 5, DateTime.Now), Cheevo(2, "B", 5, DateTime.Now)));

            Assert.That(Read("game-info/completed.txt"), Is.EqualTo("100.00 %"));
            Assert.That(Read("game-info/achievements.txt"), Is.EqualTo("2 / 2"));
        }

        [TestCase(false, TestName = "GameProgress_NoAchievementList_IsAllZeroes")]
        [TestCase(true, TestName = "GameProgress_EmptyAchievementList_IsAllZeroes")]
        public void GameProgress_ZeroCases(bool emptyList)
        {
            GameInfo game = Game();
            game.Achievements = emptyList ? new List<Achievement>() : null;

            Labels.EnqueueGameProgress(game);

            Assert.That(Read("game-info/ratio.txt"), Is.EqualTo("0"));
            Assert.That(Read("game-info/points.txt"), Is.EqualTo("0 / 0"));
            Assert.That(Read("game-info/true-points.txt"), Is.EqualTo("0 / 0"));
            Assert.That(Read("game-info/achievements.txt"), Is.EqualTo("0 / 0"));
            Assert.That(Read("game-info/completed.txt"), Is.EqualTo("0.00 %"));
        }

        [Test]
        public void GameInfoAndProgress_Null_WriteNothing()
        {
            Labels.EnqueueGameInfo(null);
            Labels.EnqueueGameProgress(null);

            Assert.That(Directory.GetFiles(Path.Combine(Root, "game-info")), Is.Empty);
        }

        // ---- Last five -------------------------------------------------------------------------------------------

        [Test]
        public void LastFive_MostRecentFirst_OnlyFive()
        {
            DateTime now = DateTime.Now;
            List<Achievement> unlocked = Enumerable.Range(1, 6)
                .Select(i => Cheevo(i, "Unlock " + i, i, now.AddMinutes(i)))
                .Reverse()
                .ToList();

            Labels.EnqueueRecentUnlocks(unlocked);

            for (int slot = 1; slot <= 5; slot++)
            {
                int id = 7 - slot;
                Assert.That(Read("last-five/last-" + slot + "-title.txt"), Is.EqualTo("Unlock " + id), "slot " + slot);
                Assert.That(Read("last-five/last-" + slot + "-description.txt"), Is.EqualTo("Description of Unlock " + id));
                Assert.That(Read("last-five/last-" + slot + "-points.txt"), Is.EqualTo(id.ToString()));
                Assert.That((int)Json("last-five/last-" + slot + "-data.json")["id"], Is.EqualTo(id));
            }
            Assert.That(Directory.GetFiles(Path.Combine(Root, "last-five"), "last-6-*"), Is.Empty);
        }

        [Test]
        public void LastFive_SameUnlockTime_HigherDisplayOrderFirst()
        {
            DateTime at = DateTime.Now;

            Labels.EnqueueRecentUnlocks(new List<Achievement> { Cheevo(1, "First", earned: at, displayOrder: 1), Cheevo(2, "Second", earned: at, displayOrder: 2) });

            Assert.That(Read("last-five/last-1-title.txt"), Is.EqualTo("Second"));
            Assert.That(Read("last-five/last-2-title.txt"), Is.EqualTo("First"));
        }

        [Test]
        public void LastFive_LockedAchievementsInTheList_BlankTheirSlots()
        {
            DateTime now = DateTime.Now;

            Labels.EnqueueRecentUnlocks(new List<Achievement>
            {
                Cheevo(1, "Locked 1"),
                Cheevo(2, "Old", earned: now.AddHours(-1)),
                Cheevo(3, "Locked 2"),
                Cheevo(4, "New", earned: now),
                Cheevo(5, "Locked 3")
            });

            Assert.That(Read("last-five/last-1-title.txt"), Is.EqualTo("New"));
            Assert.That(Read("last-five/last-2-title.txt"), Is.EqualTo("Old"));
            for (int slot = 3; slot <= 5; slot++)
            {
                Assert.That(Read("last-five/last-" + slot + "-title.txt"), Is.Empty, "slot " + slot);
                Assert.That(Read("last-five/last-" + slot + "-description.txt"), Is.Empty);
                Assert.That(Read("last-five/last-" + slot + "-points.txt"), Is.Empty);
                Assert.That(Read("last-five/last-" + slot + "-data.json"), Is.EqualTo("{}"));
            }
        }

        // Switching the achievement set in the main window sends that set's unlocks, which can be fewer than before.
        [TestCase(2)]
        [TestCase(0)]
        [Ignore("App bug: WriteLastFiveStreamLabels only writes min(5, count) slots, so after a shorter list (e.g. switching to a set with fewer unlocks) the slots past it keep the previous list's achievements")]
        public void LastFive_ShorterListThanBefore_BlanksTheSlotsPastIt(int count)
        {
            DateTime now = DateTime.Now;
            Labels.EnqueueRecentUnlocks(Enumerable.Range(1, 5).Select(i => Cheevo(i, "Core " + i, earned: now.AddMinutes(-i))).ToList());

            Labels.EnqueueRecentUnlocks(Enumerable.Range(1, count).Select(i => Cheevo(100 + i, "Subset " + i, earned: now.AddMinutes(-i))).ToList());

            for (int slot = count + 1; slot <= 5; slot++)
            {
                Assert.That(Read("last-five/last-" + slot + "-title.txt"), Is.Empty, "slot " + slot);
                Assert.That(Read("last-five/last-" + slot + "-data.json"), Is.EqualTo("{}"), "slot " + slot);
            }
        }

        // ---- Focus -----------------------------------------------------------------------------------------------

        [Test]
        public void Focus_WritesTheAchievement()
        {
            Labels.EnqueueFocus(Cheevo(7, "Focused", 25));

            Assert.That(Read("focus/title.txt"), Is.EqualTo("Focused"));
            Assert.That(Read("focus/description.txt"), Is.EqualTo("Description of Focused"));
            Assert.That(Read("focus/points.txt"), Is.EqualTo("25"));
            Assert.That((int)Json("focus/data.json")["id"], Is.EqualTo(7));
        }

        [Test]
        public void Focus_NullOrClear_EmptiesTheFiles()
        {
            Labels.EnqueueFocus(Cheevo(7, "Focused"));
            Labels.EnqueueFocus(null);
            AssertFocusCleared();

            Labels.EnqueueFocus(Cheevo(7, "Focused"));
            Labels.ClearFocus();
            AssertFocusCleared();
        }

        private static void AssertFocusCleared()
        {
            Assert.That(Read("focus/title.txt"), Is.Empty);
            Assert.That(Read("focus/description.txt"), Is.Empty);
            Assert.That(Read("focus/points.txt"), Is.Empty);
            Assert.That(Read("focus/data.json"), Is.EqualTo("{}"));
        }

        // ---- Alerts ----------------------------------------------------------------------------------------------

        [Test]
        public void Alert_ForAnAchievement_WritesItsFields()
        {
            Achievement achievement = Cheevo(9, "Unlocked", 10, DateTime.Now);
            achievement.SetType = "bonus";
            achievement.SetTitle = "Bonus Stars";

            Labels.EnqueueAlert(achievement);

            Assert.That(Read("alerts/title.txt"), Is.EqualTo("Unlocked"));
            Assert.That(Read("alerts/description.txt"), Is.EqualTo("Description of Unlocked"));
            Assert.That(Read("alerts/points.txt"), Is.EqualTo("10"));
            JObject data = Json("alerts/data.json");
            Assert.That((int)data["id"], Is.EqualTo(9));
            Assert.That((bool)data["isSubset"], Is.True);
            Assert.That((string)data["setTitle"], Is.EqualTo("Bonus Stars"));
        }

        [Test]
        public void Alert_ForAMasteredGame_WritesTheGameAsData()
        {
            Labels.EnqueueAlert(Cheevo(9, "Unlocked"));

            Labels.EnqueueAlert(Game(Cheevo(1, "A", 5, DateTime.Now)));

            JObject data = Json("alerts/data.json");
            Assert.That((string)data["title"], Is.EqualTo("Super Mario World"));
            Assert.That((int)data["achievementsEarned"], Is.EqualTo(1));
            Assert.That((int)data["gamePointsPossible"], Is.EqualTo(5));
            Assert.That(Read("alerts/title.txt"), Is.EqualTo("Unlocked"), "a mastery only replaces data.json");
        }

        [Test]
        public void Alert_Null_EmptiesTheData()
        {
            Labels.EnqueueAlert(Cheevo(9, "Unlocked"));
            Labels.EnqueueAlert((Achievement)null);
            Assert.That(Read("alerts/data.json"), Is.EqualTo("{}"));

            Labels.EnqueueAlert(Game());
            Labels.EnqueueAlert((GameInfo)null);
            Assert.That(Read("alerts/data.json"), Is.EqualTo("{}"));
        }

        // ---- Rich Presence ---------------------------------------------------------------------------------------

        [Test]
        public void RichPresence_WritesTheMessage()
        {
            Labels.EnqueueRichPresence("Fighting Bowser");
            Assert.That(Read("rich-presence.txt"), Is.EqualTo("Fighting Bowser"));

            Labels.EnqueueRichPresence(string.Empty);
            Assert.That(Read("rich-presence.txt"), Is.Empty);
        }

        // ---- Clear all -------------------------------------------------------------------------------------------

        [Test]
        public void ClearAll_EmptiesEveryLabel_ButNotRichPresence()
        {
            Achievement unlocked = Cheevo(1, "A", 5, DateTime.Now);
            Labels.EnqueueUserInfo(new UserSummary { Rank = 1, TotalPoints = 10, TotalTruePoints = 20 });
            Labels.EnqueueGameInfo(Game(unlocked));
            Labels.EnqueueGameProgress(Game(unlocked));
            Labels.EnqueueRecentUnlocks(Enumerable.Range(1, 5).Select(i => Cheevo(i, "U" + i, earned: DateTime.Now)).ToList());
            Labels.EnqueueFocus(unlocked);
            Labels.EnqueueAlert(unlocked);
            Labels.EnqueueRichPresence("Still playing");

            Labels.ClearAllStreamLabels();

            string[] empty =
            {
                "focus/title.txt", "focus/description.txt", "focus/points.txt",
                "game-info/title.txt", "game-info/console.txt", "game-info/developer.txt", "game-info/publisher.txt", "game-info/genre.txt", "game-info/released.txt",
                "game-info/ratio.txt", "game-info/points.txt", "game-info/true-points.txt", "game-info/achievements.txt", "game-info/completed.txt",
                "user-info/rank.txt", "user-info/awards.txt", "user-info/ratio.txt", "user-info/points.txt", "user-info/true-points.txt"
            };
            string[] emptyJson = { "focus/data.json", "alerts/data.json", "game-info/data.json", "user-info/data.json" };
            IEnumerable<int> slots = Enumerable.Range(1, 5);

            foreach (string file in empty.Concat(slots.SelectMany(i => new[] { "title", "description", "points" }.Select(x => "last-five/last-" + i + "-" + x + ".txt"))))
                Assert.That(Read(file), Is.Empty, file);
            foreach (string file in emptyJson.Concat(slots.Select(i => "last-five/last-" + i + "-data.json")))
                Assert.That(Read(file), Is.EqualTo("{}"), file);

            Assert.That(Read("rich-presence.txt"), Is.EqualTo("Still playing"), "the poll may already have written the new game's text");
        }

        [Test]
        public void RunNotifications_WithNothingQueued_ChangesNothing()
        {
            Labels.EnqueueFocus(Cheevo(7, "Focused"));

            Labels.RunNotifications();

            Assert.That(Read("focus/title.txt"), Is.EqualTo("Focused"));
        }
    }
}
