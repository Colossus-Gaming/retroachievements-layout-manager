using NUnit.Framework;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using WireMock.Logging;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Retro_Achievement_Tracker.Tests.Http
{
    // Every public call of the RA client over real HTTP: FakeRa for the normal shapes, a bare WireMock server
    // (Odd) for payloads FakeRa never produces.
    [TestFixture]
    public class RetroAchievementAPIClientTests
    {
        private FakeRa ra;
        private RetroAchievementAPIClient client;
        private FakeGame smw;
        private WireMockServer odd;

        private static readonly DateTime At = new DateTime(2024, 5, 1, 12, 34, 56, DateTimeKind.Utc);

        [SetUp]
        public void SetUp()
        {
            ra = new FakeRa();
            smw = ra.AddGame(228, "Super Mario World", 4, ("bonus", "Bonus Stars", 2), ("specialty", "Speedrun", 3));
            client = new RetroAchievementAPIClient(FakeRa.UserName, FakeRa.ApiKey, ra.Url);
        }

        [TearDown]
        public void TearDown()
        {
            ra.Dispose();
            odd?.Stop();
            odd = null;
        }

        // ---- Helpers -------------------------------------------------------------------------------------------

        private ILogEntry LastRequest(string pathFragment) => ra.Server.LogEntries.Last(x => x.RequestMessage.Path.Contains(pathFragment));

        private static string Param(ILogEntry entry, string key) => entry.RequestMessage.Query[key].Single();

        private static string Header(ILogEntry entry, string name) =>
            entry.RequestMessage.Headers.First(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value.Single();

        // A client against a bare server answering `path` with `body` (single quotes become double quotes).
        private RetroAchievementAPIClient Odd(string path, string body, int status = 200, string retryAfter = null)
        {
            if (odd == null)
                odd = WireMockServer.Start();

            IResponseBuilder response = Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/json").WithBody(body.Replace('\'', '"'));
            if (retryAfter != null)
                response = response.WithHeader("Retry-After", retryAfter);
            odd.Given(Request.Create().WithPath(path).UsingGet()).RespondWith(response);

            return new RetroAchievementAPIClient(FakeRa.UserName, FakeRa.ApiKey, odd.Url);
        }

        private int OddCallsTo(string pathFragment) => odd.LogEntries.Count(x => x.RequestMessage.Path.Contains(pathFragment));

        // Callers pass lambdas here: Assert.ThrowsAsync itself would find them ambiguous in C# 7.3.
        private static RAApiException Throws(Func<Task> call) => Assert.ThrowsAsync<RAApiException>(call);

        private const string V1User = "{'LastActivity': {'User': 'TestUser'}, 'TotalPoints': 7, 'TotalTruePoints': 9, 'Rank': 3, 'LastGameID': 228, 'UserPic': '/UserPic/TestUser.png'}";

        // ---- v1 ------------------------------------------------------------------------------------------------

        [Test]
        public async Task GetUserSummary_SendsUserAndKey_AndReadsTheSummary()
        {
            UserSummary user = await client.GetUserSummary();

            ILogEntry request = LastRequest("API_GetUserSummary.php");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Param(request, "z"), Is.EqualTo(FakeRa.UserName));
                Assert.That(Param(request, "y"), Is.EqualTo(FakeRa.ApiKey));
                Assert.That(Param(request, "u"), Is.EqualTo(FakeRa.UserName));

                Assert.That(user.UserName, Is.EqualTo(FakeRa.UserName));
                Assert.That(user.TotalPoints, Is.EqualTo(ra.Points));
                Assert.That(user.TotalTruePoints, Is.EqualTo(ra.TruePoints));
                Assert.That(user.Rank, Is.EqualTo(ra.Rank));
                Assert.That(user.Motto, Is.EqualTo(ra.Motto));
                Assert.That(user.RichPresenceMsg, Is.EqualTo(ra.RichPresence));
                Assert.That(user.LastGameID, Is.EqualTo(228));
                Assert.That(user.UserPic, Is.EqualTo("/UserPic/" + FakeRa.UserName + ".png"));
            }
        }

        [Test]
        public async Task GetGameInfoAndProgress_SendsGameId_AndCountsHardcoreUnlocksOnly()
        {
            ra.Unlock(smw.Core.Achievements[0], hardcore: true, atUtc: At);
            ra.Unlock(smw.Core.Achievements[1], hardcore: false, atUtc: At);

            GameInfo game = await client.GetGameInfoAndProgress(228);

            ILogEntry request = LastRequest("API_GetGameInfoAndUserProgress.php");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Param(request, "g"), Is.EqualTo("228"));
                Assert.That(Param(request, "y"), Is.EqualTo(FakeRa.ApiKey));
                Assert.That(Param(request, "u"), Is.EqualTo(FakeRa.UserName));

                Assert.That(game.Id, Is.EqualTo(228));
                Assert.That(game.Title, Is.EqualTo("Super Mario World"));
                Assert.That(game.ConsoleName, Is.EqualTo("Super Nintendo Entertainment System"));
                Assert.That(game.Achievements.Select(x => x.Id), Is.EquivalentTo(smw.Core.Achievements.Select(x => x.Id)));
                Assert.That(game.Achievements.Where(x => x.DateEarned.HasValue).Select(x => x.Id), Is.EqualTo(new[] { smw.Core.Achievements[0].Id }));
                Assert.That(game.Achievements.Single(x => x.DateEarned.HasValue).DateEarned, Is.EqualTo(new DateTime(2024, 5, 1, 12, 34, 56)));
            }
        }

        [Test]
        public async Task GetGameInfoExtended_SendsGameIdAsI_AndHasNoProgress()
        {
            ra.Unlock(smw.Core.Achievements[0], atUtc: At);

            GameInfo game = await client.GetGameInfoExtended(228);

            ILogEntry request = LastRequest("API_GetGameExtended.php");
            Assert.That(Param(request, "i"), Is.EqualTo("228"));
            Assert.That(Param(request, "y"), Is.EqualTo(FakeRa.ApiKey));
            Assert.That(game.Id, Is.EqualTo(228));
            Assert.That(game.Achievements, Has.Count.EqualTo(4));
            Assert.That(game.AchievementsEarned, Is.Zero);
        }

        [Test]
        public async Task GetRecentlyPlayedGames_ReadsTheGameList()
        {
            List<GameInfo> games = await client.GetRecentlyPlayedGames();

            ILogEntry request = LastRequest("API_GetUserRecentlyPlayedGames.php");
            Assert.That(Param(request, "u"), Is.EqualTo(FakeRa.UserName));
            Assert.That(Param(request, "y"), Is.EqualTo(FakeRa.ApiKey));
            Assert.That(games.Select(x => x.Id), Is.EqualTo(new[] { 228L }));
            Assert.That(games[0].Title, Is.EqualTo("Super Mario World"));
            Assert.That(games[0].ConsoleId, Is.EqualTo(3));
            Assert.That(games[0].LastPlayed, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(5)));
        }

        [Test]
        public async Task GetRecentAchievements_SendsMinutes_AndKeepsHardcoreOnly()
        {
            DateTime now = FakeRa.Truncate(DateTime.UtcNow);
            ra.Unlock(smw.Core.Achievements[0], hardcore: true, atUtc: now);
            ra.Unlock(smw.Core.Achievements[1], hardcore: false, atUtc: now);
            ra.Unlock(smw.Subsets[0].Achievements[0], hardcore: true, atUtc: now.AddSeconds(-1));

            List<Achievement> unlocks = await client.GetRecentAchievements(90);

            Assert.That(Param(LastRequest("API_GetUserRecentAchievements.php"), "m"), Is.EqualTo("90"));
            Assert.That(unlocks.Select(x => x.Id), Is.EqualTo(new[] { smw.Core.Achievements[0].Id, smw.Subsets[0].Achievements[0].Id }));
            // A subset unlock reports the subset's own game id.
            Assert.That(unlocks.Select(x => x.GameId), Is.EqualTo(new[] { 228, (int)smw.Subsets[0].GameId }));
            Assert.That(unlocks[0].DateEarned, Is.EqualTo(DateTime.SpecifyKind(now, DateTimeKind.Unspecified)));
            Assert.That(unlocks[0].Title, Is.EqualTo(smw.Core.Achievements[0].Title));
        }

        [Test]
        public async Task GetRecentAchievements_NothingRecent_IsEmpty()
        {
            ra.Unlock(smw.Core.Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));

            Assert.That(await client.GetRecentAchievements(60), Is.Empty);
        }

        [Test]
        public async Task GetRecentAchievements_DropsUnlocksWithoutHardcoreMode()
        {
            RetroAchievementAPIClient c = Odd("/API/API_GetUserRecentAchievements.php",
                "[{'AchievementID': 1, 'HardcoreMode': 1, 'Date': '2024-05-01 12:00:00'}, {'AchievementID': 2, 'Date': '2024-05-01 12:00:00'}, {'AchievementID': 3, 'HardcoreMode': '1', 'Date': '2024-05-01 12:00:00'}]");

            List<Achievement> unlocks = await c.GetRecentAchievements(60);

            Assert.That(unlocks.Select(x => x.Id), Is.EqualTo(new[] { 1, 3 }));
        }

        [Test]
        public void V1_ErrorStatus_ThrowsRAApiExceptionWithTheStatus()
        {
            ra.Fail("API_GetGameInfoAndUserProgress", 500);

            RAApiException e = Throws(() => client.GetGameInfoAndProgress(228));

            Assert.That(e.StatusCode, Is.EqualTo(500));
            Assert.That(e.RetryAfterSeconds, Is.Zero);
            Assert.That(e.Message, Does.Contain("500"));
        }

        [Test]
        public void V1_WrongKey_ThrowsUnauthorized()
        {
            RetroAchievementAPIClient wrongKey = new RetroAchievementAPIClient(FakeRa.UserName, "wrong-key", ra.Url);

            Assert.That(Throws(() => wrongKey.GetRecentlyPlayedGames()).StatusCode, Is.EqualTo(401));
        }

        // ---- RAApiException: Retry-After -----------------------------------------------------------------------

        [Test]
        public void RetryAfter_AsDeltaSeconds()
        {
            ra.Fail("API_GetUserSummary", 429, retryAfterSeconds: 45);

            RAApiException e = Throws(() => client.GetUserSummary());

            Assert.That(e.StatusCode, Is.EqualTo(429));
            Assert.That(e.RetryAfterSeconds, Is.EqualTo(45));
        }

        [Test]
        public void RetryAfter_AsHttpDate_IsSecondsFromNow()
        {
            string date = DateTimeOffset.UtcNow.AddSeconds(120).ToString("R", CultureInfo.InvariantCulture);
            RetroAchievementAPIClient c = Odd("/API/API_GetUserSummary.php", "{}", 503, date);

            RAApiException e = Throws(() => c.GetUserSummary());

            Assert.That(e.StatusCode, Is.EqualTo(503));
            // The header has whole seconds and the request takes a moment.
            Assert.That(e.RetryAfterSeconds, Is.InRange(100, 120));
        }

        [Test]
        public void RetryAfter_AsPastHttpDate_IsZero()
        {
            string date = DateTimeOffset.UtcNow.AddHours(-1).ToString("R", CultureInfo.InvariantCulture);
            RetroAchievementAPIClient c = Odd("/API/API_GetUserSummary.php", "{}", 429, date);

            Assert.That(Throws(() => c.GetUserSummary()).RetryAfterSeconds, Is.Zero);
        }

        // ---- v2 user -------------------------------------------------------------------------------------------

        [Test]
        public async Task GetUser_AsksV2WithKeyHeaderAndJsonApiAccept_AndSkipsV1()
        {
            UserSummary user = await client.GetUser();

            ILogEntry request = LastRequest("/v2/users/" + FakeRa.UserName);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Header(request, "X-API-Key"), Is.EqualTo(FakeRa.ApiKey));
                Assert.That(Header(request, "Accept"), Is.EqualTo("application/vnd.api+json"));
                Assert.That(request.RequestMessage.Query, Is.Null.Or.Empty, "no y= key in the URL");
                Assert.That(ra.CallsTo("API_GetUserSummary"), Is.Zero);

                Assert.That(user.UserName, Is.EqualTo(FakeRa.UserName));
                Assert.That(user.TotalPoints, Is.EqualTo(ra.Points));
                Assert.That(user.TotalTruePoints, Is.EqualTo(ra.TruePoints));
                Assert.That(user.Rank, Is.EqualTo(ra.Rank));
                Assert.That(user.Motto, Is.EqualTo(ra.Motto));
                Assert.That(user.RichPresenceMsg, Is.EqualTo(ra.RichPresence));
                Assert.That(user.UserPic, Is.EqualTo("/UserPic/" + FakeRa.UserName + ".png"), "v2 has no picture path: it is v1's");
            }
        }

        [Test]
        public async Task GetUser_MissingFields_FallBackToUserNameAndZero()
        {
            RetroAchievementAPIClient c = Odd("/v2/users/" + FakeRa.UserName, "{'data': {'type': 'users', 'id': '01X', 'attributes': {'motto': 'm', 'rankHardcore': null}}}");

            UserSummary user = await c.GetUser();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(user.UserName, Is.EqualTo(FakeRa.UserName));
                Assert.That(user.Motto, Is.EqualTo("m"));
                Assert.That(user.RichPresenceMsg, Is.Null);
                Assert.That(user.TotalPoints, Is.Zero);
                Assert.That(user.TotalTruePoints, Is.Zero);
                Assert.That(user.Rank, Is.Zero);
                Assert.That(OddCallsTo("API_GetUserSummary"), Is.Zero);
            }
        }

        [Test]
        public async Task GetUser_PrefersDisplayName()
        {
            RetroAchievementAPIClient c = Odd("/v2/users/" + FakeRa.UserName, "{'data': {'attributes': {'displayName': 'Renamed', 'pointsHardcore': 5}}}");

            UserSummary user = await c.GetUser();

            Assert.That(user.UserName, Is.EqualTo("Renamed"));
            Assert.That(user.TotalPoints, Is.EqualTo(5));
        }

        [TestCase(401)]
        [TestCase(403)]
        [TestCase(404)]
        [TestCase(500)]
        [TestCase(503)]
        public async Task GetUser_V2Refuses_FallsBackToV1(int status)
        {
            ra.Fail("/v2/users/", status);

            UserSummary user = await client.GetUser();

            Assert.That(ra.CallsTo("/v2/users/"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.EqualTo(1));
            Assert.That(user.UserPic, Is.EqualTo("/UserPic/" + FakeRa.UserName + ".png"), "came from v1");
            Assert.That(user.TotalPoints, Is.EqualTo(ra.Points));
        }

        [TestCase("{'data': null}")]
        [TestCase("{}")]
        [TestCase("{'data': {'type': 'users'}}")]
        [TestCase("{'data': {'attributes': 'oops'}}")]
        [TestCase("{'data': {'attributes': []}}")]
        [TestCase("{'data': {'attributes': null}}")]
        public async Task GetUser_V2WithoutAttributesObject_FallsBackToV1(string body)
        {
            RetroAchievementAPIClient c = Odd("/v2/users/" + FakeRa.UserName, body);
            Odd("/API/API_GetUserSummary.php", V1User);

            UserSummary user = await c.GetUser();

            Assert.That(OddCallsTo("API_GetUserSummary"), Is.EqualTo(1));
            Assert.That(user.TotalPoints, Is.EqualTo(7));
            Assert.That(user.UserPic, Is.EqualTo("/UserPic/TestUser.png"));
        }

        [Test]
        public void GetUser_V2RateLimited_ThrowsWithoutCallingV1()
        {
            ra.Fail("/v2/users/", 429, retryAfterSeconds: 30);

            RAApiException e = Throws(() => client.GetUser());

            Assert.That(e.StatusCode, Is.EqualTo(429));
            Assert.That(e.RetryAfterSeconds, Is.EqualTo(30));
            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.Zero);
        }

        [Test]
        public void GetUser_WrongKey_ThrowsV1sUnauthorized()
        {
            RetroAchievementAPIClient wrongKey = new RetroAchievementAPIClient(FakeRa.UserName, "wrong-key", ra.Url);

            Assert.That(Throws(() => wrongKey.GetUser()).StatusCode, Is.EqualTo(401));
            Assert.That(ra.CallsTo("/v2/users/"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.EqualTo(1));
        }

        // ---- v2 achievement sets -------------------------------------------------------------------------------

        [Test]
        public async Task GetAchievementSets_ReadsEachSetsRoleForThisGame_CoreFirst()
        {
            List<AchievementSet> sets = await client.GetAchievementSets(228);

            ILogEntry request = LastRequest("/v2/games/228");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Param(request, "include"), Is.EqualTo("achievementSets"));
                Assert.That(Header(request, "X-API-Key"), Is.EqualTo(FakeRa.ApiKey));
                Assert.That(Header(request, "Accept"), Is.EqualTo("application/vnd.api+json"));

                Assert.That(sets.Select(x => x.Type), Is.EqualTo(new[] { "core", "bonus", "specialty" }));
                Assert.That(sets.Select(x => x.Id), Is.EqualTo(smw.Sets.Select(x => x.Id)));
                Assert.That(sets.Select(x => x.Title), Is.EqualTo(new[] { "Super Mario World", "Bonus Stars", "Speedrun" }));
                Assert.That(sets[1].BadgeUri, Is.EqualTo(ra.Url + "/Images/set-" + smw.Subsets[0].Id + ".png"));
                // Core definitions come from v1, so the core set stays empty even though the pages list them.
                Assert.That(sets[0].Achievements, Is.Empty);
                Assert.That(sets[1].Achievements.Select(x => x.Id), Is.EqualTo(smw.Subsets[0].Achievements.Select(x => x.Id)));
                Assert.That(sets[2].Achievements.Select(x => x.Id), Is.EqualTo(smw.Subsets[1].Achievements.Select(x => x.Id)));
            }
        }

        [Test]
        public async Task GetAchievementSets_MapsSubsetDefinitions()
        {
            FakeAchievement expected = smw.Subsets[0].Achievements[1];

            Achievement a = (await client.GetAchievementSets(228))[1].Achievements[1];

            string query = ra.Calls.Single(x => x.StartsWith("/v2/achievements"));
            Assert.That(query, Does.Contain("filter[gameId]=228").And.Contain("page[size]=100").And.Contain("page[number]=1"));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(a.Id, Is.EqualTo(expected.Id));
                Assert.That(a.GameId, Is.EqualTo(228), "the base game's id");
                Assert.That(a.Title, Is.EqualTo(expected.Title));
                Assert.That(a.Description, Is.EqualTo(expected.Description));
                Assert.That(a.Points, Is.EqualTo(expected.Points));
                Assert.That(a.TrueRatio, Is.EqualTo(expected.TrueRatio));
                Assert.That(a.BadgeUri, Is.EqualTo(ra.Url + "/Badge/" + expected.Id + ".png"));
                Assert.That(a.DisplayOrder, Is.EqualTo(expected.DisplayOrder));
                Assert.That(a.SetId, Is.EqualTo(smw.Subsets[0].Id));
                Assert.That(a.SetTitle, Is.EqualTo("Bonus Stars"));
                Assert.That(a.SetType, Is.EqualTo("bonus"));
                Assert.That(a.IsSubset, Is.True);
                Assert.That(a.DateEarned, Is.Null);
            }
        }

        [Test]
        public async Task GetAchievementSets_SubsetListedFirst_StillPutsCoreFirst_AndSkipsOtherResources()
        {
            RetroAchievementAPIClient c = Odd("/v2/games/77", @"{'data': {'type': 'games', 'id': '77'}, 'included': [
                {'type': 'achievement-sets', 'id': '9', 'attributes': {'title': 'Extra', 'types': [{'gameId': 770, 'type': 'core'}, {'gameId': 77, 'type': 'exclusive'}]}},
                {'type': 'games', 'id': '770', 'attributes': {'title': 'Not a set'}},
                {'type': 'achievement-sets', 'id': '8', 'attributes': {'title': 'Main', 'types': [{'gameId': 77, 'type': 'core'}]}}]}");
            Odd("/v2/achievements", @"{'data': [
                {'type': 'achievements', 'id': '5', 'attributes': {'title': 'Odd one'}, 'relationships': {'achievementSet': {'data': {'type': 'achievement-sets', 'id': '9'}}}},
                {'type': 'achievements', 'id': '6', 'attributes': {'title': 'No set'}}],
                'meta': {'page': {'currentPage': 1, 'lastPage': 1}}}");

            List<AchievementSet> sets = await c.GetAchievementSets(77);

            Assert.That(sets.Select(x => x.Id), Is.EqualTo(new[] { 8, 9 }));
            Assert.That(sets.Select(x => x.Type), Is.EqualTo(new[] { "core", "exclusive" }));
            Assert.That(sets[0].BadgeUri, Is.Null);
            // Missing numbers become 0.
            Achievement a = sets[1].Achievements.Single();
            Assert.That(new[] { a.Id, a.Points, a.TrueRatio, a.DisplayOrder }, Is.EqualTo(new[] { 5, 0, 0, 0 }));
            Assert.That(a.Title, Is.EqualTo("Odd one"));
        }

        [Test]
        public async Task GetAchievementSets_CoreOnly_DoesNotFetchDefinitions()
        {
            ra.AddGame(5, "Core only", 3);

            List<AchievementSet> sets = await client.GetAchievementSets(5);

            Assert.That(sets.Select(x => x.Type), Is.EqualTo(new[] { "core" }));
            Assert.That(ra.CallsTo("/v2/achievements"), Is.Zero);
        }

        [Test]
        public async Task GetAchievementSets_PagesThroughMoreThanAHundred()
        {
            FakeGame big = ra.AddGame(1, "Big", 10, ("bonus", "Huge", 150));

            List<AchievementSet> sets = await client.GetAchievementSets(1);

            List<string> pages = ra.Calls.Where(x => x.StartsWith("/v2/achievements")).ToList();
            Assert.That(pages, Has.Count.EqualTo(2));
            Assert.That(pages[0], Does.EndWith("page[number]=1"));
            Assert.That(pages[1], Does.EndWith("page[number]=2"));
            Assert.That(sets[1].Achievements.Select(x => x.Id), Is.EqualTo(big.Subsets[0].Achievements.Select(x => x.Id)));
        }

        [Test]
        public async Task GetAchievementSets_StopsAfterTwentyPages()
        {
            ra.AddGame(1, "Endless", 0, ("bonus", "Huge", 2050));

            List<AchievementSet> sets = await client.GetAchievementSets(1);

            Assert.That(ra.CallsTo("/v2/achievements"), Is.EqualTo(20));
            Assert.That(sets[1].Achievements, Has.Count.EqualTo(2000));
        }

        [Test]
        public async Task GetAchievementSets_IsCachedPerClient_UntilForgotten()
        {
            List<AchievementSet> first = await client.GetAchievementSets(228);
            List<AchievementSet> second = await client.GetAchievementSets(228);

            Assert.That(second, Is.SameAs(first));
            Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("/v2/achievements"), Is.EqualTo(1));

            await new RetroAchievementAPIClient(FakeRa.UserName, FakeRa.ApiKey, ra.Url).GetAchievementSets(228);
            Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(2), "a new client has its own cache");

            client.ForgetSets(228);
            List<AchievementSet> third = await client.GetAchievementSets(228);
            Assert.That(third, Is.Not.SameAs(first));
            Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(3));
        }

        [Test]
        public async Task GetAchievementSets_Failure_IsNotCached()
        {
            ra.Fail("/v2/games/", 500, times: 1);

            Assert.That(Throws(() => client.GetAchievementSets(228)).StatusCode, Is.EqualTo(500));
            Assert.That(await client.GetAchievementSets(228), Has.Count.EqualTo(3));
        }

        // ---- v2 set unlocks ------------------------------------------------------------------------------------

        [Test]
        public async Task GetSetUnlocks_ReturnsHardcoreUnlockTimes_AsUnspecifiedUtc()
        {
            FakeSet bonus = smw.Subsets[0];
            ra.Unlock(bonus.Achievements[0], hardcore: true, atUtc: At);
            ra.Unlock(bonus.Achievements[1], hardcore: false, atUtc: At);
            ra.Unlock(smw.Core.Achievements[0], hardcore: true, atUtc: At);

            Dictionary<int, DateTime> unlocks = await client.GetSetUnlocks(bonus.Id);

            ILogEntry request = LastRequest("/player-achievements");
            Assert.That(request.RequestMessage.Path, Is.EqualTo("/v2/users/" + FakeRa.UserName + "/player-achievements"));
            Assert.That(Header(request, "X-API-Key"), Is.EqualTo(FakeRa.ApiKey));
            Assert.That(ra.Calls.Single(x => x.Contains("/player-achievements")), Does.Contain("filter[achievementSetId]=" + bonus.Id).And.Contain("page[number]=1"));

            Assert.That(unlocks.Keys, Is.EqualTo(new[] { bonus.Achievements[0].Id }));
            DateTime at = unlocks[bonus.Achievements[0].Id];
            Assert.That(at, Is.EqualTo(new DateTime(2024, 5, 1, 12, 34, 56)));
            Assert.That(at.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        }

        [Test]
        public async Task GetSetUnlocks_NothingUnlocked_IsEmpty()
        {
            Assert.That(await client.GetSetUnlocks(smw.Subsets[1].Id), Is.Empty);
        }

        [Test]
        public async Task GetSetUnlocks_OffsetTimes_AreConvertedToUtc()
        {
            RetroAchievementAPIClient c = Odd("/v2/users/" + FakeRa.UserName + "/player-achievements", @"{'data': [
                {'attributes': {'unlockedAt': '2024-05-01T10:00:00+02:00', 'unlockedHardcoreAt': '2024-05-01T14:34:56+02:00'}, 'relationships': {'achievement': {'data': {'id': '1'}}}},
                {'attributes': {'unlockedAt': '2024-05-01T10:00:00Z'}, 'relationships': {'achievement': {'data': {'id': '2'}}}},
                {'attributes': {'unlockedHardcoreAt': '2024-05-01T10:00:00Z'}}],
                'meta': {'page': {'lastPage': 1}}}");

            Dictionary<int, DateTime> unlocks = await c.GetSetUnlocks(9);

            Assert.That(unlocks.Keys, Is.EqualTo(new[] { 1 }));
            Assert.That(unlocks[1], Is.EqualTo(new DateTime(2024, 5, 1, 12, 34, 56)));
            Assert.That(unlocks[1].Kind, Is.EqualTo(DateTimeKind.Unspecified));
        }

        [Test]
        public async Task GetSetUnlocks_PagesThroughMoreThanAHundred()
        {
            FakeGame big = ra.AddGame(1, "Big", 0, ("bonus", "Huge", 150));
            big.Subsets[0].Achievements.ForEach(x => ra.Unlock(x, atUtc: At));

            Dictionary<int, DateTime> unlocks = await client.GetSetUnlocks(big.Subsets[0].Id);

            Assert.That(ra.CallsTo("/player-achievements"), Is.EqualTo(2));
            Assert.That(unlocks.Keys, Is.EquivalentTo(big.Subsets[0].Achievements.Select(x => x.Id)));
        }

        [Test]
        public async Task GetSetUnlocks_StopsAfterTwentyPages()
        {
            FakeGame big = ra.AddGame(1, "Endless", 0, ("bonus", "Huge", 2050));
            big.Subsets[0].Achievements.ForEach(x => ra.Unlock(x, atUtc: At));

            Dictionary<int, DateTime> unlocks = await client.GetSetUnlocks(big.Subsets[0].Id);

            Assert.That(ra.CallsTo("/player-achievements"), Is.EqualTo(20));
            Assert.That(unlocks, Has.Count.EqualTo(2000));
        }

        [Test]
        public void GetSetUnlocks_RateLimited_Throws()
        {
            ra.Fail("/player-achievements", 429, retryAfterSeconds: 60);

            RAApiException e = Throws(() => client.GetSetUnlocks(smw.Subsets[0].Id));

            Assert.That(e.StatusCode, Is.EqualTo(429));
            Assert.That(e.RetryAfterSeconds, Is.EqualTo(60));
        }
    }
}
