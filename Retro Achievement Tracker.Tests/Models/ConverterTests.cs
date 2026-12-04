using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Retro_Achievement_Tracker.Tests.Models
{
    // The v1 JSON shapes (as FakeRa and RA serve them) read into the models, and the camelCase JSON the models write
    // for stream-labels/*/data.json and the overlay pages. Invariant culture: dates are written with DateTime.ToString().
    [TestFixture, SetCulture("")]
    public class ConverterTests
    {
        private static readonly string Media = Constants.RETRO_ACHIEVEMENTS_MEDIA_URL;

        private static T Read<T>(string json) => JsonConvert.DeserializeObject<T>(json.Replace('\'', '"'));

        // ---- Achievement ---------------------------------------------------------------------------------------

        [Test]
        public void Achievement_ReadsEveryV1Field()
        {
            Achievement a = Read<Achievement>(@"{'ID': 1001, 'GameID': 228, 'GameTitle': 'Super Mario World', 'Title': 'Star Road',
                'Description': 'Find it', 'Points': 10, 'TrueRatio': 25, 'BadgeName': '250336', 'DisplayOrder': 3,
                'DateEarnedHardcore': '2024-05-01 12:34:56'}");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(a.Id, Is.EqualTo(1001));
                Assert.That(a.GameId, Is.EqualTo(228));
                Assert.That(a.GameTitle, Is.EqualTo("Super Mario World"));
                Assert.That(a.Title, Is.EqualTo("Star Road"));
                Assert.That(a.Description, Is.EqualTo("Find it"));
                Assert.That(a.Points, Is.EqualTo(10));
                Assert.That(a.TrueRatio, Is.EqualTo(25));
                Assert.That(a.BadgeUri, Is.EqualTo(Media + "/Badge/250336.png"));
                Assert.That(a.DisplayOrder, Is.EqualTo(3));
                Assert.That(a.DateEarned, Is.EqualTo(new DateTime(2024, 5, 1, 12, 34, 56)));
                Assert.That(a.SetType, Is.EqualTo("core"));
            }
        }

        [Test]
        public void Achievement_AchievementIdWinsOverId()
        {
            Assert.That(Read<Achievement>("{'AchievementID': 2002}").Id, Is.EqualTo(2002));
            Assert.That(Read<Achievement>("{'ID': 1001, 'AchievementID': 2002}").Id, Is.EqualTo(2002));
            Assert.That(Read<Achievement>("{'AchievementID': 2002, 'ID': 1001}").Id, Is.EqualTo(2002));
        }

        [Test]
        public void Achievement_NumbersSentAsStrings_AreParsed()
        {
            Achievement a = Read<Achievement>("{'ID': '1001', 'GameID': '228', 'Points': '10', 'TrueRatio': '25', 'DisplayOrder': '3'}");

            Assert.That(new[] { a.Id, a.GameId, a.Points, a.TrueRatio, a.DisplayOrder }, Is.EqualTo(new[] { 1001, 228, 10, 25, 3 }));
        }

        [Test]
        public void Achievement_HardcoreDateWinsOverDate()
        {
            Achievement a = Read<Achievement>("{'ID': 1, 'Date': '2024-01-01 00:00:00', 'DateEarnedHardcore': '2024-05-01 12:34:56'}");

            Assert.That(a.DateEarned, Is.EqualTo(new DateTime(2024, 5, 1, 12, 34, 56)));
        }

        // API_GetUserRecentAchievements only has Date; the hardcore date is null or "" for a softcore-only unlock.
        [TestCase("{'ID': 1, 'Date': '2024-01-02 03:04:05'}")]
        [TestCase("{'ID': 1, 'Date': '2024-01-02 03:04:05', 'DateEarnedHardcore': null}")]
        [TestCase("{'ID': 1, 'Date': '2024-01-02 03:04:05', 'DateEarnedHardcore': ''}")]
        public void Achievement_FallsBackToDate(string json)
        {
            Assert.That(Read<Achievement>(json).DateEarned, Is.EqualTo(new DateTime(2024, 1, 2, 3, 4, 5)));
        }

        // The softcore DateEarned of API_GetGameInfoAndUserProgress is not read: the tracker counts hardcore only.
        [TestCase("{'ID': 1}")]
        [TestCase("{'ID': 1, 'Date': null, 'DateEarnedHardcore': null}")]
        [TestCase("{'ID': 1, 'Date': '', 'DateEarnedHardcore': ''}")]
        [TestCase("{'ID': 1, 'DateEarned': '2024-01-02 03:04:05', 'DateEarnedHardcore': null}")]
        public void Achievement_WithoutAHardcoreOrRecentDate_IsNotEarned(string json)
        {
            Assert.That(Read<Achievement>(json).DateEarned, Is.Null);
        }

        [Test]
        public void Achievement_WithoutBadgeName_HasNoBadge()
        {
            Assert.That(Read<Achievement>("{'ID': 1}").BadgeUri, Is.Null);
        }

        [Test]
        public void Achievement_WritesCamelCase_SkipsNulls_AndDatesAsStrings()
        {
            Achievement a = new Achievement
            {
                Id = 1001, GameId = 228, Title = "Star Road", Points = 10, TrueRatio = 25, DisplayOrder = 3, BadgeUri = "b.png",
                DateEarned = new DateTime(2024, 5, 1, 12, 34, 56), SetId = 9, SetTitle = "Bonus Stars", SetType = "bonus"
            };

            JObject json = JObject.Parse(JsonConvert.SerializeObject(a));

            Assert.That(json.Properties().Select(x => x.Name), Is.EquivalentTo(new[]
            {
                "id", "gameId", "title", "points", "trueRatio", "badgeUri", "displayOrder", "dateEarned", "setId", "setTitle", "setType", "isSubset"
            }));
            using (Assert.EnterMultipleScope())
            {
                Assert.That((int)json["id"], Is.EqualTo(1001));
                Assert.That((string)json["title"], Is.EqualTo("Star Road"));
                Assert.That(json["dateEarned"].Type, Is.EqualTo(JTokenType.String));
                Assert.That((string)json["dateEarned"], Is.EqualTo("05/01/2024 12:34:56"));
                Assert.That((bool)json["isSubset"], Is.True);
                Assert.That((string)json["setType"], Is.EqualTo("bonus"));
            }
        }

        [Test]
        public void Achievement_Unearned_HasNoDateEarned()
        {
            JObject json = JObject.Parse(JsonConvert.SerializeObject(new Achievement { Id = 1 }));

            Assert.That(json.ContainsKey("dateEarned"), Is.False);
            Assert.That((bool)json["isSubset"], Is.False);
        }

        // ---- GameInfo ------------------------------------------------------------------------------------------

        private const string GameJson = @"{
            'ID': 228, 'Title': 'Super Mario World', 'ConsoleID': 3, 'ImageIcon': '/Images/228-icon.png',
            'ImageTitle': '/Images/228-title.png', 'ImageIngame': '/Images/228-ingame.png', 'ImageBoxArt': '/Images/228-box.png',
            'Publisher': 'Nintendo', 'Developer': 'Nintendo EAD', 'Genre': 'Platformer', 'Released': '1990-11-21',
            'Achievements': {
                '1001': {'ID': 1001, 'Title': 'First', 'Points': 5, 'TrueRatio': 7, 'BadgeName': '1001', 'DisplayOrder': 1,
                         'DateEarned': '2024-05-01 12:00:00', 'DateEarnedHardcore': '2024-05-01 12:00:00'},
                '1002': {'ID': 1002, 'Title': 'Second', 'Points': 10, 'TrueRatio': 30, 'BadgeName': '1002', 'DisplayOrder': 2,
                         'DateEarned': '2024-05-01 13:00:00', 'DateEarnedHardcore': null},
                '1003': {'ID': 1003, 'Title': 'Third', 'Points': 25, 'TrueRatio': 80, 'BadgeName': '1003', 'DisplayOrder': 3}
            }
        }";

        [Test]
        public void GameInfo_ReadsGameInfoAndUserProgress()
        {
            GameInfo game = Read<GameInfo>(GameJson);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(game.Id, Is.EqualTo(228));
                Assert.That(game.Title, Is.EqualTo("Super Mario World"));
                Assert.That(game.ConsoleId, Is.EqualTo(3));
                Assert.That(game.ConsoleName, Is.EqualTo("Super Nintendo Entertainment System"));
                Assert.That(game.BadgeUri, Is.EqualTo(Media + "/Images/228-icon.png"));
                Assert.That(game.ImageTitle, Is.EqualTo(Media + "/Images/228-title.png"));
                Assert.That(game.ImageIngame, Is.EqualTo(Media + "/Images/228-ingame.png"));
                Assert.That(game.ImageBoxArt, Is.EqualTo(Media + "/Images/228-box.png"));
                Assert.That(game.Publisher, Is.EqualTo("Nintendo"));
                Assert.That(game.Developer, Is.EqualTo("Nintendo EAD"));
                Assert.That(game.Genre, Is.EqualTo("Platformer"));
                Assert.That(game.Released, Is.EqualTo("1990-11-21"));
                Assert.That(game.LastPlayed, Is.Null);
                Assert.That(game.Claims, Is.Empty);

                Assert.That(game.Achievements.Select(x => x.Id), Is.EqualTo(new[] { 1001, 1002, 1003 }));
                Assert.That(game.Achievements.Select(x => x.Title), Is.EqualTo(new[] { "First", "Second", "Third" }));
                Assert.That(game.Achievements[0].DateEarned, Is.EqualTo(new DateTime(2024, 5, 1, 12, 0, 0)));
                Assert.That(game.Achievements[1].DateEarned, Is.Null, "softcore only");
                Assert.That(game.Achievements[2].BadgeUri, Is.EqualTo(Media + "/Badge/1003.png"));
                Assert.That(game.AchievementsEarned, Is.EqualTo(1));
                Assert.That(game.GamePointsPossible, Is.EqualTo(40));
            }
        }

        [Test]
        public void GameInfo_GameIdWinsOverId()
        {
            Assert.That(Read<GameInfo>("{'GameID': 229}").Id, Is.EqualTo(229));
            Assert.That(Read<GameInfo>("{'ID': 228, 'GameID': 229}").Id, Is.EqualTo(229));
            Assert.That(Read<GameInfo>("{'GameID': 229, 'ID': 228}").Id, Is.EqualTo(229));
        }

        // PHP sends an empty array, not an object, for a game without achievements.
        [TestCase("{'ID': 1, 'Achievements': []}")]
        [TestCase("{'ID': 1, 'Achievements': {}}")]
        public void GameInfo_NoAchievements_IsAnEmptyList(string json)
        {
            Assert.That(Read<GameInfo>(json).Achievements, Is.Not.Null.And.Empty);
        }

        [Test]
        public void GameInfo_WithoutAchievementsField_LeavesAchievementsNull()
        {
            Assert.That(Read<GameInfo>("{'ID': 1}").Achievements, Is.Null);
        }

        [Test]
        public void GameInfo_RecentlyPlayed_ReadsGameIdAndLastPlayed()
        {
            List<GameInfo> games = Read<List<GameInfo>>(@"[
                {'GameID': 228, 'Title': 'Super Mario World', 'ConsoleID': 3, 'LastPlayed': '2024-05-01 12:34:56'},
                {'GameID': 1, 'Title': 'Sonic the Hedgehog', 'ConsoleID': 1, 'LastPlayed': '2024-04-30 08:00:00'}]");

            Assert.That(games.Select(x => x.Id), Is.EqualTo(new[] { 228L, 1L }));
            Assert.That(games.Select(x => x.ConsoleName), Is.EqualTo(new[] { "Super Nintendo Entertainment System", "Sega Genesis" }));
            Assert.That(games[0].LastPlayed, Is.EqualTo(new DateTime(2024, 5, 1, 12, 34, 56)));
        }

        [Test]
        public void GameInfo_FromAnArray_ReadsClaims()
        {
            GameInfo game = Read<GameInfo>(@"[
                {'User': 'Dev1', 'SetType': 0, 'ClaimType': 0, 'Created': '2024-01-01 00:00:00', 'Expiration': '2024-04-01 00:00:00'},
                {'User': 'Dev2', 'SetType': 1, 'ClaimType': 1, 'Created': '2024-02-01 00:00:00', 'Expiration': '2024-05-01 00:00:00'}]");

            Assert.That(game.Claims.Select(x => x.User), Is.EqualTo(new[] { "Dev1", "Dev2" }));
            Assert.That(game.Claims[1].SetType, Is.EqualTo(1));
            Assert.That(game.Claims[1].ClaimType, Is.EqualTo(1));
            Assert.That(game.Claims[1].Created, Is.EqualTo("2024-02-01 00:00:00"));
            Assert.That(game.Claims[1].Expiration, Is.EqualTo("2024-05-01 00:00:00"));
            Assert.That(game.Achievements, Is.Null);
        }

        [Test]
        public void GameInfo_WritesCamelCase_WithTotals_AndWithoutLists()
        {
            GameInfo game = Read<GameInfo>(GameJson);
            game.LastPlayed = new DateTime(2024, 5, 2, 8, 0, 0);
            game.Sets = new List<AchievementSet> { new AchievementSet() };

            string text = JsonConvert.SerializeObject(game);
            JObject json = JObject.Parse(text);

            Assert.That(json.Properties().Select(x => x.Name), Is.EquivalentTo(new[]
            {
                "id", "title", "consoleId", "badgeUri", "imageTitle", "imageIngame", "imageBoxArt", "publisher", "developer", "genre",
                "released", "consoleName", "achievementsEarned", "achievementsPossible", "gameTruePointsPossible", "gameTruePointsEarned",
                "gamePointsPossible", "gamePointsEarned", "percentComplete", "lastPlayed"
            }));
            using (Assert.EnterMultipleScope())
            {
                Assert.That((long)json["id"], Is.EqualTo(228));
                Assert.That((string)json["consoleName"], Is.EqualTo("Super Nintendo Entertainment System"));
                Assert.That((int)json["achievementsEarned"], Is.EqualTo(1));
                Assert.That((int)json["achievementsPossible"], Is.EqualTo(3));
                Assert.That((int)json["gamePointsEarned"], Is.EqualTo(5));
                Assert.That((int)json["gameTruePointsPossible"], Is.EqualTo(117));
                Assert.That((string)json["percentComplete"], Is.EqualTo("33.33"));
                Assert.That(text, Does.Contain("\"lastPlayed\":\"2024-05-02T08:00:00\""));
            }
        }

        // ---- UserSummary ---------------------------------------------------------------------------------------

        private const string UserJson = @"{
            'RecentlyPlayedCount': 1, 'LastActivity': {'ID': 0, 'timestamp': null, 'User': 'TestUser'},
            'Motto': 'Test motto', 'RichPresenceMsg': 'Exploring World 1', 'TotalPoints': 1000, 'TotalTruePoints': 2500,
            'Rank': 42, 'LastGameID': 228, 'UserPic': '/UserPic/TestUser.png',
            'RecentAchievements': {
                '228': {
                    '1001': {'ID': 1001, 'GameID': 228, 'Title': 'First', 'Points': 5, 'BadgeName': '1001', 'DateAwarded': '2024-05-01 12:00:00'},
                    '1002': {'ID': 1002, 'GameID': 228, 'Title': 'Second', 'Points': 10, 'BadgeName': '1002'}
                },
                '1': {
                    '2001': {'ID': 2001, 'GameID': 1, 'Title': 'Rings', 'Points': 3, 'BadgeName': '2001'}
                }
            }
        }";

        [Test]
        public void UserSummary_ReadsV1Summary()
        {
            UserSummary user = Read<UserSummary>(UserJson);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(user.UserName, Is.EqualTo("TestUser"));
                Assert.That(user.Motto, Is.EqualTo("Test motto"));
                Assert.That(user.RichPresenceMsg, Is.EqualTo("Exploring World 1"));
                Assert.That(user.TotalPoints, Is.EqualTo(1000));
                Assert.That(user.TotalTruePoints, Is.EqualTo(2500));
                Assert.That(user.Rank, Is.EqualTo(42));
                Assert.That(user.LastGameID, Is.EqualTo(228));
                Assert.That(user.UserPic, Is.EqualTo("/UserPic/TestUser.png"));
                Assert.That(user.Achievements.Select(x => x.Id), Is.EqualTo(new[] { 1001, 1002, 2001 }));
                Assert.That(user.Achievements.Select(x => x.GameId), Is.EqualTo(new[] { 228, 228, 1 }));
            }
        }

        // RA sends Rank null for users below the ranking threshold.
        [TestCase("{'Rank': null, 'TotalPoints': 5}")]
        [TestCase("{'Rank': '', 'TotalPoints': 5}")]
        public void UserSummary_UnrankedUser_HasRankZero(string json)
        {
            UserSummary user = Read<UserSummary>(json);

            Assert.That(user.Rank, Is.Zero);
            Assert.That(user.TotalPoints, Is.EqualTo(5));
        }

        [Test]
        public void UserSummary_EmptyRecentAchievements_IsAnEmptyList()
        {
            Assert.That(Read<UserSummary>("{'RecentAchievements': []}").Achievements, Is.Not.Null.And.Empty);
        }

        [Test]
        public void UserSummary_WritesCamelCase_WithRatio_AndWithoutAchievements()
        {
            UserSummary user = Read<UserSummary>(UserJson);

            JObject json = JObject.Parse(JsonConvert.SerializeObject(user));

            Assert.That(json.Properties().Select(x => x.Name), Is.EquivalentTo(new[]
            {
                "userName", "lastGameID", "totalPoints", "totalTruePoints", "rank", "motto", "richPresenceMsg", "userPic", "retroRatio"
            }));
            Assert.That((string)json["userName"], Is.EqualTo("TestUser"));
            Assert.That((int)json["totalPoints"], Is.EqualTo(1000));
            Assert.That((string)json["retroRatio"], Is.EqualTo("2.50"));
        }

        [Test]
        public void UserSummary_WithoutMotto_LeavesItOut()
        {
            JObject json = JObject.Parse(JsonConvert.SerializeObject(new UserSummary { UserName = "TestUser", TotalPoints = 1 }));

            Assert.That(json.ContainsKey("motto"), Is.False);
            Assert.That(json.ContainsKey("userPic"), Is.False);
        }
    }
}
