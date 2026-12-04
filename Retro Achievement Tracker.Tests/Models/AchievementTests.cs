using NUnit.Framework;
using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Retro_Achievement_Tracker.Tests.Models
{
    [TestFixture]
    public class AchievementTests
    {
        private static readonly DateTime Earned = new DateTime(2024, 5, 1, 12, 0, 0);

        [Test]
        public void Equals_ComparesIdOnly()
        {
            Achievement a = new Achievement { Id = 1, Title = "A", DateEarned = Earned };

            Assert.That(a.Equals(new Achievement { Id = 1, Title = "B" }), Is.True);
            Assert.That(a.Equals(new Achievement { Id = 2, Title = "A", DateEarned = Earned }), Is.False);
            Assert.That(a.Equals(null), Is.False);
        }

        // Every consumer (achievement list, recent unlocks, last-five labels) sorts and then reverses.
        [Test]
        public void SortThenReverse_GivesNewestUnlocksFirst_ThenLockedInDisplayOrder()
        {
            List<Achievement> achievements = new List<Achievement>
            {
                new Achievement { Id = 10, DisplayOrder = 2 },
                new Achievement { Id = 11, DisplayOrder = 1, DateEarned = Earned },
                new Achievement { Id = 12, DisplayOrder = 1 },
                new Achievement { Id = 13, DisplayOrder = 3, DateEarned = Earned.AddHours(1) },
                new Achievement { Id = 14, DisplayOrder = 2, DateEarned = Earned.AddHours(1) },
                new Achievement { Id = 15, DisplayOrder = 3 }
            };

            achievements.Sort();
            achievements.Reverse();

            Assert.That(achievements.Select(x => x.Id), Is.EqualTo(new[] { 13, 14, 11, 12, 10, 15 }));
        }

        [Test]
        public void CompareTo_UnearnedSortsBeforeEarned()
        {
            Achievement earned = new Achievement { Id = 1, DateEarned = Earned };
            Achievement locked = new Achievement { Id = 2 };

            Assert.That(locked.CompareTo(earned), Is.Negative);
            Assert.That(earned.CompareTo(locked), Is.Positive);
        }

        [Test]
        public void CompareTo_BothEarned_OlderFirst_ThenDisplayOrder_ThenId()
        {
            Achievement first = new Achievement { Id = 9, DisplayOrder = 5, DateEarned = Earned };
            Achievement later = new Achievement { Id = 1, DisplayOrder = 1, DateEarned = Earned.AddSeconds(1) };
            Achievement sameTimeHigherOrder = new Achievement { Id = 2, DisplayOrder = 6, DateEarned = Earned };
            Achievement sameTimeSameOrder = new Achievement { Id = 10, DisplayOrder = 5, DateEarned = Earned };

            Assert.That(first.CompareTo(later), Is.Negative);
            Assert.That(first.CompareTo(sameTimeHigherOrder), Is.Negative);
            Assert.That(first.CompareTo(sameTimeSameOrder), Is.Negative);
            Assert.That(first.CompareTo(new Achievement { Id = 9, DisplayOrder = 5, DateEarned = Earned }), Is.Zero);
        }

        [Test]
        public void CompareTo_BothLocked_HigherDisplayOrderFirst_ThenId()
        {
            Achievement low = new Achievement { Id = 9, DisplayOrder = 1 };
            Achievement high = new Achievement { Id = 1, DisplayOrder = 2 };

            Assert.That(high.CompareTo(low), Is.Negative);
            Assert.That(low.CompareTo(high), Is.Positive);
            Assert.That(new Achievement { Id = 1, DisplayOrder = 1 }.CompareTo(low), Is.Negative);
        }

        [TestCase("core", false)]
        [TestCase("bonus", true)]
        [TestCase("specialty", true)]
        [TestCase("exclusive", true)]
        public void IsSubset_FollowsSetType(string setType, bool isSubset)
        {
            Assert.That(new Achievement { SetType = setType }.IsSubset, Is.EqualTo(isSubset));
        }

        [Test]
        public void NewAchievement_IsCore()
        {
            Achievement a = new Achievement();

            Assert.That(a.SetType, Is.EqualTo("core"));
            Assert.That(a.IsSubset, Is.False);
        }

        [Test]
        public void Clone_CopiesEveryValue_AndIsIndependent()
        {
            Achievement original = new Achievement
            {
                Id = 7, GameId = 228, GameTitle = "Super Mario World", Title = "Star Road", Description = "Find it", Points = 10,
                TrueRatio = 25, BadgeUri = "b.png", DisplayOrder = 3, DateEarned = Earned, SetId = 9, SetTitle = "Bonus", SetType = "bonus"
            };

            Achievement clone = (Achievement)original.Clone();
            clone.Title = "Changed";
            clone.DateEarned = null;

            Assert.That(clone, Is.Not.SameAs(original));
            Assert.That(clone.Equals(original), Is.True);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(original.Title, Is.EqualTo("Star Road"));
                Assert.That(original.DateEarned, Is.EqualTo(Earned));
                Assert.That(clone.GameId, Is.EqualTo(228));
                Assert.That(clone.GameTitle, Is.EqualTo("Super Mario World"));
                Assert.That(clone.Description, Is.EqualTo("Find it"));
                Assert.That(clone.Points, Is.EqualTo(10));
                Assert.That(clone.TrueRatio, Is.EqualTo(25));
                Assert.That(clone.BadgeUri, Is.EqualTo("b.png"));
                Assert.That(clone.DisplayOrder, Is.EqualTo(3));
                Assert.That(clone.SetId, Is.EqualTo(9));
                Assert.That(clone.SetTitle, Is.EqualTo("Bonus"));
                Assert.That(clone.SetType, Is.EqualTo("bonus"));
            }
        }
    }
}
