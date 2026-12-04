using NUnit.Framework;
using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Retro_Achievement_Tracker.Tests.Models
{
    // Invariant culture: PercentComplete formats with the current culture (see the de-DE test).
    [TestFixture, SetCulture("")]
    public class GameInfoTests
    {
        private static readonly DateTime Earned = new DateTime(2024, 5, 1, 12, 0, 0);

        private static Achievement Ach(int id, bool earned, int points = 5, int trueRatio = 10) =>
            new Achievement { Id = id, Points = points, TrueRatio = trueRatio, DateEarned = earned ? Earned.AddMinutes(id) : (DateTime?)null };

        private static GameInfo Game(params Achievement[] achievements) =>
            new GameInfo { Id = 228, Title = "Super Mario World", BadgeUri = "game.png", ConsoleId = 3, Achievements = achievements.ToList() };

        [Test]
        public void Totals_CountOnlyEarnedAchievementsAsEarned()
        {
            GameInfo game = Game(Ach(1, true, 5, 10), Ach(2, false, 10, 25), Ach(3, true, 25, 60));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(game.AchievementsEarned, Is.EqualTo(2));
                Assert.That(game.AchievementsPossible, Is.EqualTo(3));
                Assert.That(game.GamePointsEarned, Is.EqualTo(30));
                Assert.That(game.GamePointsPossible, Is.EqualTo(40));
                Assert.That(game.GameTruePointsEarned, Is.EqualTo(70));
                Assert.That(game.GameTruePointsPossible, Is.EqualTo(95));
            }
        }

        [Test]
        public void Totals_WithoutAchievements_AreZero()
        {
            GameInfo game = new GameInfo();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(game.AchievementsEarned, Is.Zero);
                Assert.That(game.AchievementsPossible, Is.Zero);
                Assert.That(game.GamePointsEarned, Is.Zero);
                Assert.That(game.GamePointsPossible, Is.Zero);
                Assert.That(game.GameTruePointsEarned, Is.Zero);
                Assert.That(game.GameTruePointsPossible, Is.Zero);
            }
        }

        [TestCase(0, "0.00")]
        [TestCase(1, "33.33")]
        [TestCase(2, "66.67")]
        [TestCase(3, "100.00")]
        public void PercentComplete_HasTwoDecimals(int earned, string expected)
        {
            GameInfo game = Game(Ach(1, earned > 0), Ach(2, earned > 1), Ach(3, earned > 2));

            Assert.That(game.PercentComplete, Is.EqualTo(expected));
        }

        // MainWindow parses it back with float.Parse in the same culture, so the round trip holds; the
        // game-info data.json carries the localised string.
        [Test, SetCulture("de-DE")]
        public void PercentComplete_UsesTheCurrentCultureDecimalSeparator()
        {
            Assert.That(Game(Ach(1, true), Ach(2, false)).PercentComplete, Is.EqualTo("50,00"));
        }

        [Test]
        [Ignore("App bug: a game with no achievements gives PercentComplete \"NaN\" (0/0f); MainWindow.cs:579 casts float.Parse of it to int.MinValue")]
        public void PercentComplete_WithNoAchievements_IsZero()
        {
            Assert.That(Game().PercentComplete, Is.EqualTo("0.00"));
        }

        [TestCase(1, "Sega Genesis")]
        [TestCase(3, "Super Nintendo Entertainment System")]
        [TestCase(12, "Sony Playstation")]
        [TestCase(41, "Sony PSP")]
        [TestCase(76, "NEC TurboGrafx-CD")]
        public void ConsoleId_SetsConsoleName(long consoleId, string name)
        {
            GameInfo game = new GameInfo { ConsoleId = consoleId };

            Assert.That(game.ConsoleId, Is.EqualTo(consoleId));
            Assert.That(game.ConsoleName, Is.EqualTo(name));
        }

        [Test]
        public void ConsoleId_Unknown_KeepsIdAndLeavesNameEmpty()
        {
            GameInfo game = new GameInfo { ConsoleId = 999 };

            Assert.That(game.ConsoleId, Is.EqualTo(999));
            Assert.That(game.ConsoleName, Is.Null);
        }

        [Test]
        public void ForSet_CoreOrNull_ReturnsTheSameGame()
        {
            GameInfo game = Game(Ach(1, true));

            Assert.That(game.ForSet(null), Is.SameAs(game));
            Assert.That(game.ForSet(new AchievementSet { Id = 7, Title = "Super Mario World", Type = "core" }), Is.SameAs(game));
        }

        [Test]
        public void ForSet_Subset_ShowsTheSetsTitleBadgeAndAchievements_AndLeavesTheGameAlone()
        {
            GameInfo game = Game(Ach(1, true), Ach(2, false));
            List<Achievement> coreAchievements = game.Achievements;
            AchievementSet bonus = new AchievementSet { Id = 9, Title = "Bonus Stars", Type = "bonus", BadgeUri = "set.png", Achievements = { Ach(50, true) } };

            GameInfo view = game.ForSet(bonus);

            Assert.That(view, Is.Not.SameAs(game));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(view.Title, Is.EqualTo("Super Mario World [Subset - Bonus Stars]"));
                Assert.That(view.BadgeUri, Is.EqualTo("set.png"));
                Assert.That(view.Achievements, Is.SameAs(bonus.Achievements));
                Assert.That(view.AchievementsPossible, Is.EqualTo(1));
                Assert.That(view.Id, Is.EqualTo(228));
                Assert.That(view.ConsoleName, Is.EqualTo("Super Nintendo Entertainment System"));

                Assert.That(game.Title, Is.EqualTo("Super Mario World"));
                Assert.That(game.BadgeUri, Is.EqualTo("game.png"));
                Assert.That(game.Achievements, Is.SameAs(coreAchievements));
                Assert.That(game.AchievementsPossible, Is.EqualTo(2));
            }
        }

        [Test]
        public void ForSet_SubsetWithoutBadge_KeepsTheGameBadge()
        {
            GameInfo view = Game().ForSet(new AchievementSet { Id = 9, Title = "Speedrun", Type = "specialty" });

            Assert.That(view.BadgeUri, Is.EqualTo("game.png"));
            Assert.That(view.Title, Is.EqualTo("Super Mario World [Subset - Speedrun]"));
        }

        [Test]
        public void Sort_PutsTheMostRecentlyPlayedFirst()
        {
            List<GameInfo> games = new List<GameInfo>
            {
                new GameInfo { Id = 1, LastPlayed = Earned },
                new GameInfo { Id = 2, LastPlayed = Earned.AddDays(2) },
                new GameInfo { Id = 3, LastPlayed = Earned.AddDays(1) }
            };

            games.Sort();

            Assert.That(games.Select(x => x.Id), Is.EqualTo(new[] { 2, 3, 1 }));
        }

        [Test]
        public void CompareTo_AgainstNullOrNeverPlayed_SortsAfterIt()
        {
            GameInfo played = new GameInfo { LastPlayed = Earned };

            Assert.That(played.CompareTo(null), Is.EqualTo(1));
            Assert.That(played.CompareTo(new GameInfo()), Is.EqualTo(1));
            Assert.That(new GameInfo().CompareTo(played), Is.EqualTo(-1));
        }

        [Test]
        public void AchievementSet_IsCore_OnlyForTheCoreType()
        {
            Assert.That(new AchievementSet().IsCore, Is.True);
            Assert.That(new AchievementSet { Type = "bonus" }.IsCore, Is.False);
            Assert.That(new AchievementSet { Type = "specialty" }.IsCore, Is.False);
        }

        [Test]
        public void AchievementSet_IsComplete_WhenEveryAchievementIsEarned_ButNotWhenEmpty()
        {
            Assert.That(new AchievementSet().IsComplete, Is.False);
            Assert.That(new AchievementSet { Achievements = { Ach(1, true), Ach(2, false) } }.IsComplete, Is.False);
            Assert.That(new AchievementSet { Achievements = { Ach(1, true), Ach(2, true) } }.IsComplete, Is.True);
        }

        [TestCase("core", "Super Mario World", "Core Set")]
        [TestCase("bonus", "Bonus Stars", "Bonus Set: Bonus Stars")]
        [TestCase("specialty", "Speedrun", "Specialty Set: Speedrun")]
        [TestCase("exclusive", "Kaizo", "Exclusive Set: Kaizo")]
        public void AchievementSet_ToString_NamesTheRoleAndTitle(string type, string title, string expected)
        {
            Assert.That(new AchievementSet { Type = type, Title = title }.ToString(), Is.EqualTo(expected));
        }
    }
}
