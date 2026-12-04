using NUnit.Framework;

namespace Retro_Achievement_Tracker.Tests.Models
{
    [TestFixture, SetCulture("")]
    public class UserSummaryTests
    {
        [TestCase(2500, 1000, "2.50")]
        [TestCase(1, 3, "0.33")]
        [TestCase(2, 3, "0.67")]
        [TestCase(0, 100, "0.00")]
        public void RetroRatio_IsTruePointsOverPoints_WithTwoDecimals(int truePoints, int points, string expected)
        {
            Assert.That(new UserSummary { TotalTruePoints = truePoints, TotalPoints = points }.RetroRatio, Is.EqualTo(expected));
        }

        [Test, SetCulture("de-DE")]
        public void RetroRatio_UsesTheCurrentCultureDecimalSeparator()
        {
            Assert.That(new UserSummary { TotalTruePoints = 2500, TotalPoints = 1000 }.RetroRatio, Is.EqualTo("2,50"));
        }

        [Test]
        [Ignore("App bug: a user with 0 points gets RetroRatio \"NaN\" (0/0f), written to stream-labels/user-info/ratio.txt and the user-info label")]
        public void RetroRatio_WithNoPoints_IsZero()
        {
            Assert.That(new UserSummary().RetroRatio, Is.EqualTo("0.00"));
        }

        [Test]
        public void Equals_ComparesGameAndScores_NotText()
        {
            UserSummary user = new UserSummary { UserName = "A", Motto = "m", RichPresenceMsg = "rp", LastGameID = 228, TotalPoints = 10, TotalTruePoints = 20, Rank = 3 };

            Assert.That(user.Equals(new UserSummary { UserName = "B", Motto = "x", RichPresenceMsg = "y", LastGameID = 228, TotalPoints = 10, TotalTruePoints = 20, Rank = 3 }), Is.True);
            Assert.That(user.Equals(new UserSummary { LastGameID = 229, TotalPoints = 10, TotalTruePoints = 20, Rank = 3 }), Is.False);
            Assert.That(user.Equals(new UserSummary { LastGameID = 228, TotalPoints = 11, TotalTruePoints = 20, Rank = 3 }), Is.False);
            Assert.That(user.Equals(new UserSummary { LastGameID = 228, TotalPoints = 10, TotalTruePoints = 21, Rank = 3 }), Is.False);
            Assert.That(user.Equals(new UserSummary { LastGameID = 228, TotalPoints = 10, TotalTruePoints = 20, Rank = 4 }), Is.False);
            Assert.That(user.Equals(null), Is.False);
        }

        [Test]
        public void Clone_IsACopy()
        {
            UserSummary user = new UserSummary { UserName = "A", TotalPoints = 10, Rank = 3 };

            UserSummary clone = (UserSummary)user.Clone();
            clone.TotalPoints = 99;

            Assert.That(clone, Is.Not.SameAs(user));
            Assert.That(clone.UserName, Is.EqualTo("A"));
            Assert.That(user.TotalPoints, Is.EqualTo(10));
        }
    }
}
