using NUnit.Framework;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Retro_Achievement_Tracker.Tests.Tracking
{
    // The whole tracking loop (poll, load game and sets, apply unlocks, detect alerts and masteries, back off on
    // errors) against a fake RA server over real HTTP.
    [TestFixture]
    public class TrackerTests
    {
        private FakeRa ra;
        private Tracker tracker;
        private DateTime now;
        private List<Progress> updates;
        private int userUpdates;
        private FakeGame smw;

        [SetUp]
        public void SetUp()
        {
            ra = new FakeRa();
            smw = ra.AddGame(228, "Super Mario World", 4, ("bonus", "Bonus Stars", 2), ("specialty", "Speedrun", 3));

            now = DateTime.UtcNow;
            tracker = new Tracker { UtcNow = () => now };
            updates = new List<Progress>();
            userUpdates = 0;
            tracker.GameUpdated += updates.Add;
            tracker.UserUpdated += () => userUpdates++;
            tracker.Start(Client());
        }

        [TearDown]
        public void TearDown() => ra.Dispose();

        private RetroAchievementAPIClient Client(string key = FakeRa.ApiKey) => new RetroAchievementAPIClient(FakeRa.UserName, key, ra.Url);

        // A poll, `minutes` after the previous one.
        private async Task<bool> Poll(double minutes = 0.5)
        {
            now = now.AddMinutes(minutes);
            return await tracker.Poll();
        }

        private Progress Last => updates.Last();

        private int UserFetches => ra.Calls.Count(x => x == "/v2/users/" + FakeRa.UserName);

        [Test]
        public async Task FirstPoll_LoadsUserGameAndEverySet_AsANewGameWithoutAlerts()
        {
            ra.Unlock(smw.Core.Achievements[0], atUtc: DateTime.UtcNow.AddDays(-3));
            ra.Unlock(smw.Subsets[0].Achievements[0], atUtc: DateTime.UtcNow.AddDays(-2));

            Assert.That(await Poll(), Is.True);

            Assert.That(tracker.PollError, Is.Null);
            Assert.That(tracker.User.UserName, Is.EqualTo(FakeRa.UserName));
            Assert.That(tracker.User.TotalPoints, Is.EqualTo(ra.Points));
            Assert.That(tracker.User.Rank, Is.EqualTo(ra.Rank));
            Assert.That(tracker.User.RichPresenceMsg, Is.EqualTo(ra.RichPresence));

            Assert.That(tracker.Game.Id, Is.EqualTo(228));
            Assert.That(tracker.Game.Sets.Select(x => x.Type), Is.EqualTo(new[] { "core", "bonus", "specialty" }));
            Assert.That(tracker.Game.Sets.Select(x => x.Achievements.Count), Is.EqualTo(new[] { 4, 2, 3 }));
            Assert.That(tracker.AllAchievements.Where(x => x.DateEarned.HasValue).Select(x => x.Id),
                Is.EquivalentTo(new[] { smw.Core.Achievements[0].Id, smw.Subsets[0].Achievements[0].Id }));

            Assert.That(updates, Has.Count.EqualTo(1));
            Assert.That(Last.NewGame, Is.True);
            Assert.That(Last.Alerts, Is.Empty);
            Assert.That(userUpdates, Is.EqualTo(1));
        }

        [Test]
        public async Task SubsetAchievements_CarryTheirSet()
        {
            await Poll();

            Achievement bonus = tracker.Game.Sets[1].Achievements[0];
            Assert.That(bonus.IsSubset, Is.True);
            Assert.That(bonus.SetType, Is.EqualTo("bonus"));
            Assert.That(bonus.SetTitle, Is.EqualTo("Bonus Stars"));
            Assert.That(bonus.SetId, Is.EqualTo(smw.Subsets[0].Id));
            Assert.That(bonus.GameTitle, Is.EqualTo("Super Mario World"));
            Assert.That(tracker.Game.Sets[0].Achievements.All(x => !x.IsSubset && x.SetId == smw.Core.Id), Is.True);
        }

        [Test]
        public async Task FirstPoll_CallBudget_IsOneCallPerResource()
        {
            await Poll();

            Assert.That(UserFetches, Is.EqualTo(1));
            Assert.That(ra.CallsTo("/v2/users/" + FakeRa.UserName + "/player-achievements"), Is.EqualTo(2), "one page per subset, none for core");
            Assert.That(ra.CallsTo("API_GetUserRecentlyPlayedGames"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("API_GetGameInfoAndUserProgress"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("/v2/achievements"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.Zero, "v1 summary is only the fallback");
            Assert.That(ra.Calls, Has.Count.EqualTo(7));
        }

        [Test]
        public async Task SteadyState_IsTwoSmallV1Calls()
        {
            await Poll();
            ra.ClearCalls();

            await Poll();
            await Poll();

            Assert.That(ra.Calls, Has.Count.EqualTo(4));
            Assert.That(ra.CallsTo("API_GetUserRecentlyPlayedGames"), Is.EqualTo(2));
            Assert.That(ra.CallsTo("API_GetUserRecentAchievements"), Is.EqualTo(2));
            Assert.That(updates, Has.Count.EqualTo(1), "nothing changed, nothing to show");
        }

        [Test]
        public async Task CoreUnlock_AlertsOnce_AndRefreshesRank()
        {
            await Poll();
            ra.ClearCalls();

            FakeAchievement unlocked = smw.Core.Achievements[2];
            ra.Unlock(unlocked);
            ra.Points += unlocked.Points;
            ra.Rank = 41;
            await Poll();

            Assert.That(Last.NewGame, Is.False);
            Assert.That(Last.Unlocked.Select(x => x.Id), Is.EqualTo(new[] { unlocked.Id }));
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { unlocked.Id }));
            Assert.That(Last.Alerts[0].IsSubset, Is.False);
            Assert.That(Last.Mastered, Is.Empty);
            Assert.That(tracker.User.Rank, Is.EqualTo(41), "points and rank move with an unlock");
            Assert.That(UserFetches, Is.EqualTo(1));

            int shown = updates.Count;
            await Poll();
            Assert.That(updates, Has.Count.EqualTo(shown), "the same unlock never alerts twice");
        }

        [Test]
        public async Task UnlockTime_ComesFromRa()
        {
            await Poll();

            DateTime at = FakeRa.Truncate(DateTime.UtcNow.AddSeconds(-20));
            ra.Unlock(smw.Core.Achievements[1], atUtc: at);
            await Poll();

            Assert.That(Last.Alerts[0].DateEarned, Is.EqualTo(at).Within(TimeSpan.FromSeconds(1)));
        }

        [Test]
        public async Task SubsetUnlock_AlertsAsSubset()
        {
            await Poll();

            ra.Unlock(smw.Subsets[1].Achievements[0]);
            await Poll();

            Assert.That(Last.Alerts, Has.Count.EqualTo(1));
            Achievement alert = Last.Alerts[0];
            Assert.That(alert.Id, Is.EqualTo(smw.Subsets[1].Achievements[0].Id));
            Assert.That(alert.IsSubset, Is.True);
            Assert.That(alert.SetType, Is.EqualTo("specialty"));
            Assert.That(alert.SetTitle, Is.EqualTo("Speedrun"));
            Assert.That(Last.Mastered, Is.Empty);
        }

        [Test]
        public async Task SubsetCompleted_ReportsThatSubsetsMastery()
        {
            ra.Unlock(smw.Subsets[0].Achievements[0], atUtc: DateTime.UtcNow.AddHours(-1));
            await Poll();

            ra.Unlock(smw.Subsets[0].Achievements[1]);
            await Poll();

            Assert.That(Last.Mastered, Has.Count.EqualTo(1));
            GameInfo mastered = Last.Mastered[0];
            Assert.That(mastered.Title, Is.EqualTo("Super Mario World [Subset - Bonus Stars]"));
            Assert.That(mastered.Achievements.Select(x => x.Id), Is.EqualTo(smw.Subsets[0].Achievements.Select(x => x.Id)));
            Assert.That(mastered.BadgeUri, Does.Contain("set-" + smw.Subsets[0].Id));
            Assert.That(mastered.Id, Is.EqualTo(228));
        }

        [Test]
        public async Task CoreCompleted_ReportsTheGamesMastery_NotTheSubsets()
        {
            smw.Core.Achievements.Take(3).ToList().ForEach(x => ra.Unlock(x, atUtc: DateTime.UtcNow.AddHours(-1)));
            await Poll();

            ra.Unlock(smw.Core.Achievements[3]);
            await Poll();

            Assert.That(Last.Mastered, Has.Count.EqualTo(1));
            Assert.That(Last.Mastered[0].Title, Is.EqualTo("Super Mario World"));
            Assert.That(Last.Mastered[0].Achievements, Has.Count.EqualTo(4));
        }

        [Test]
        public async Task SeveralUnlocksInOnePoll_AlertOldestFirst()
        {
            await Poll();

            ra.Unlock(smw.Core.Achievements[3], atUtc: DateTime.UtcNow.AddSeconds(-5));
            ra.Unlock(smw.Subsets[0].Achievements[1], atUtc: DateTime.UtcNow.AddSeconds(-15));
            ra.Unlock(smw.Core.Achievements[0], atUtc: DateTime.UtcNow.AddSeconds(-10));
            await Poll();

            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[]
            {
                smw.Subsets[0].Achievements[1].Id, smw.Core.Achievements[0].Id, smw.Core.Achievements[3].Id
            }));
        }

        [Test]
        public async Task SoftcoreUnlock_IsIgnored()
        {
            await Poll();

            ra.Unlock(smw.Core.Achievements[0], hardcore: false);
            await Poll();

            Assert.That(updates, Has.Count.EqualTo(1));
            Assert.That(tracker.AllAchievements.Any(x => x.DateEarned.HasValue), Is.False);
        }

        [Test]
        public async Task GameSwitch_ShowsTheNewGame_WithoutAlertingItsHistory()
        {
            FakeGame zelda = ra.AddGame(7, "Zelda", 3);
            ra.Unlock(zelda.Core.Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));
            await Poll();

            ra.CurrentGameId = 7;
            await Poll();

            Assert.That(tracker.Game.Title, Is.EqualTo("Zelda"));
            Assert.That(Last.NewGame, Is.True);
            Assert.That(Last.Alerts, Is.Empty);
            Assert.That(tracker.Game.Sets, Has.Count.EqualTo(1), "core only");
            Assert.That(ra.CallsTo("/v2/achievements?filter[gameId]=7"), Is.Zero, "no definitions to fetch without subsets");

            ra.Unlock(zelda.Core.Achievements[1]);
            await Poll();
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { zelda.Core.Achievements[1].Id }));
        }

        [Test]
        public async Task GameSwitch_DoesNotRefetchTheUser()
        {
            ra.AddGame(7, "Zelda", 3);
            await Poll();
            ra.ClearCalls();

            ra.CurrentGameId = 7;
            await Poll();

            Assert.That(UserFetches, Is.Zero);
            Assert.That(userUpdates, Is.EqualTo(1));
        }

        [Test]
        public async Task SetsAreCachedPerSession()
        {
            ra.AddGame(7, "Zelda", 3);
            await Poll();
            ra.CurrentGameId = 7;
            await Poll();
            ra.ClearCalls();

            ra.CurrentGameId = 228;
            await Poll();

            Assert.That(ra.CallsTo("/v2/games/228"), Is.Zero);
            Assert.That(ra.CallsTo("/v2/achievements"), Is.Zero);
            Assert.That(ra.CallsTo("/player-achievements"), Is.EqualTo(2), "unlocks are always fresh");
        }

        [Test]
        public async Task AchievementPublishedMidSession_ReloadsTheGame_AndAlertsIt()
        {
            await Poll();

            FakeAchievement added = ra.Publish(smw);
            ra.Unlock(added);
            ra.ClearCalls();
            await Poll();

            Assert.That(ra.CallsTo("API_GetGameInfoAndUserProgress"), Is.EqualTo(1));
            Assert.That(ra.CallsTo("/v2/games/228"), Is.EqualTo(1), "the cached sets were dropped");
            Assert.That(tracker.Game.Achievements.Select(x => x.Id), Does.Contain(added.Id));
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { added.Id }));
        }

        [Test]
        public async Task UnlockOfAnotherGame_IsIgnored()
        {
            FakeGame zelda = ra.AddGame(7, "Zelda", 3);
            await Poll();
            ra.ClearCalls();

            ra.Unlock(zelda.Core.Achievements[0]);
            await Poll();

            Assert.That(ra.CallsTo("API_GetGameInfoAndUserProgress"), Is.Zero);
            Assert.That(updates, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task V2Down_TracksCoreOnly_ThenAddsSetsWithin5Minutes_WithoutAlertingTheirHistory()
        {
            ra.Unlock(smw.Subsets[0].Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));
            ra.Fail("/v2/games", 503);
            await Poll();

            Assert.That(tracker.PollError, Is.Null, "the game still loads, core-only");
            Assert.That(tracker.Game.Sets, Is.Null);
            Assert.That(tracker.AllAchievements, Has.Count.EqualTo(4));

            ra.Heal();
            ra.ClearCalls();
            await Poll(1);
            Assert.That(ra.CallsTo("/v2/games"), Is.Zero, "not retried before 5 minutes");

            await Poll(5);
            Assert.That(tracker.Game.Sets, Has.Count.EqualTo(3));
            Assert.That(Last.Refresh, Is.True);
            Assert.That(Last.Alerts, Is.Empty, "unlocks that arrive with the sets happened earlier");

            ra.Unlock(smw.Subsets[0].Achievements[1]);
            await Poll();
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { smw.Subsets[0].Achievements[1].Id }));
            Assert.That(Last.Mastered.Single().Title, Does.Contain("Bonus Stars"));
        }

        [Test]
        public async Task V2DownAtLoad_SetsBackWithAReload_AlertOnlyTheNewUnlock()
        {
            smw.Subsets[0].Achievements.ForEach(x => ra.Unlock(x, atUtc: DateTime.UtcNow.AddDays(-1)));
            ra.Fail("/v2/games", 503);
            await Poll();
            Assert.That(tracker.Game.Sets, Is.Null);

            // Unknown to the core-only game, so it reloads the game, sets and all, before the 5-minute retry.
            ra.Heal();
            ra.Unlock(smw.Subsets[1].Achievements[0]);
            await Poll(1);

            Assert.That(tracker.Game.Sets, Has.Count.EqualTo(3));
            Assert.That(Last.Refresh, Is.True);
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { smw.Subsets[1].Achievements[0].Id }), "the Bonus Stars unlocks happened earlier");
            Assert.That(Last.Mastered, Is.Empty, "Bonus Stars was finished before");
        }

        [Test]
        public async Task ReloadLosingTheSets_StillAlertsNewUnlocks_AndNotTheSubsetsWhenTheyReturn()
        {
            ra.Unlock(smw.Subsets[0].Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));
            ra.Unlock(smw.Subsets[1].Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));
            await Poll();

            ra.Fail("/v2/games", 503);
            FakeAchievement added = ra.Publish(smw);
            ra.Unlock(added);
            await Poll();

            Assert.That(tracker.Game.Sets, Is.Null, "precondition: the reload lost the sets");
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { added.Id }), "fewer unlocks in view is not a progress reset");

            ra.Heal();
            await Poll(5);

            Assert.That(tracker.Game.Sets, Has.Count.EqualTo(3));
            Assert.That(Last.Alerts, Is.Empty, "the subset unlocks were seen before the sets were lost");
        }

        [Test]
        public async Task AWindowFailingToShowTheNews_IsNotAnRaError()
        {
            tracker.UserUpdated += () => throw new System.IO.IOException("label file locked");
            tracker.GameUpdated += x => throw new System.IO.IOException("label file locked");

            Assert.That(await Poll(), Is.True);

            Assert.That(tracker.PollError, Is.Null);
            Assert.That(tracker.NextPollSeconds, Is.EqualTo(Constants.POLL_SECONDS));
            Assert.That(tracker.Game.Id, Is.EqualTo(228));
        }

        [Test]
        public async Task ApiErrors_BackOffExponentially_UpTo5Minutes_ThenRecover()
        {
            await Poll();
            ra.Fail("API_GetUserRecentlyPlayedGames", 500);

            List<int> waits = new List<int>();
            for (int i = 0; i < 5; i++)
            {
                Assert.That(await Poll(), Is.True);
                waits.Add(tracker.NextPollSeconds);
            }

            Assert.That(waits, Is.EqualTo(new[] { 60, 120, 240, 300, 300 }));
            Assert.That(tracker.PollError, Is.EqualTo("RA API error 500."));

            ra.Heal();
            await Poll();
            Assert.That(tracker.PollError, Is.Null);
            Assert.That(tracker.NextPollSeconds, Is.EqualTo(Constants.POLL_SECONDS));
        }

        [Test]
        public async Task RateLimit_HonoursRetryAfter()
        {
            await Poll();
            ra.Fail("API_GetUserRecentlyPlayedGames", 429, times: 1, retryAfterSeconds: 900);

            await Poll();

            Assert.That(tracker.NextPollSeconds, Is.EqualTo(900));
            Assert.That(tracker.PollError, Is.EqualTo("RA API error 429."));
        }

        [Test]
        public async Task Unreachable_ReportsCantReachRa()
        {
            await Poll();
            ra.Dispose();

            await Poll();

            Assert.That(tracker.PollError, Is.EqualTo("Can't reach RA."));
            Assert.That(tracker.NextPollSeconds, Is.EqualTo(60));
        }

        [Test]
        public async Task AfterAnOutage_RecentUnlocksReachBackToTheLastGoodPoll()
        {
            await Poll();
            ra.Fail("API_GetUserRecentlyPlayedGames", 500, times: 2);
            await Poll(1);
            await Poll(2);

            FakeAchievement unlocked = smw.Core.Achievements[0];
            ra.Unlock(unlocked);
            ra.ClearCalls();
            await Poll(4);

            // 0.5 + 1 + 2 + 4 minutes since the last good poll: ceil(7.0) + 1.
            Assert.That(ra.Calls.Single(x => x.Contains("API_GetUserRecentAchievements")), Does.Contain("m=8"));
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { unlocked.Id }));
        }

        [Test]
        public async Task AfterADayAway_ReloadsTheGame_AndStillAlertsWhatChanged()
        {
            await Poll();

            FakeAchievement unlocked = smw.Subsets[1].Achievements[2];
            ra.Unlock(unlocked);
            ra.ClearCalls();
            await Poll(1500);

            Assert.That(ra.CallsTo("API_GetUserRecentAchievements"), Is.Zero, "RA's window is one day");
            Assert.That(ra.CallsTo("API_GetGameInfoAndUserProgress"), Is.EqualTo(1));
            Assert.That(Last.Alerts.Select(x => x.Id), Is.EqualTo(new[] { unlocked.Id }));
        }

        [Test]
        public async Task StartDuringAPoll_DropsTheOldPollsResults()
        {
            ra.AddGame(7, "Zelda", 3);
            var gate = ra.Hold("API_GetUserRecentlyPlayedGames");

            Task<bool> stale = tracker.Poll();
            Assert.That(await UiThread.WaitFor(() => ra.CallsTo("API_GetUserRecentlyPlayedGames") > 0), Is.True, "the poll reached the held request");

            tracker.Start(Client());
            gate.Set();
            ra.Heal();

            Assert.That(await stale, Is.False, "the poll belongs to the old session");
            Assert.That(tracker.Game, Is.Null);
            Assert.That(tracker.PollError, Is.Null);
            Assert.That(updates, Is.Empty);

            Assert.That(await Poll(), Is.True);
            Assert.That(tracker.Game.Id, Is.EqualTo(228));
        }

        [Test]
        public async Task RichPresence_IsRefreshedAtMostOnceAMinute_OnlyWhileWanted()
        {
            await Poll();
            ra.ClearCalls();

            await Poll(2);
            Assert.That(UserFetches, Is.Zero, "nobody shows it");

            bool wanted = true;
            tracker.WantsRichPresence = () => wanted;
            ra.RichPresence = "Fighting Bowser";
            await Poll(0.5);
            Assert.That(tracker.User.RichPresenceMsg, Is.EqualTo("Fighting Bowser"));

            ra.ClearCalls();
            await Poll(0.5);
            Assert.That(UserFetches, Is.Zero, "fetched under a minute ago");
            await Poll(0.5);
            Assert.That(UserFetches, Is.EqualTo(1));
        }

        [Test]
        public async Task UserFromV2Failing_FallsBackToV1Summary()
        {
            ra.Fail("/v2/users/" + FakeRa.UserName, 500, times: 1);

            await Poll();

            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.EqualTo(1));
            Assert.That(tracker.User.UserName, Is.EqualTo(FakeRa.UserName));
            Assert.That(tracker.User.TotalPoints, Is.EqualTo(ra.Points));
            Assert.That(tracker.User.Rank, Is.EqualTo(ra.Rank));
        }

        [Test]
        public async Task UserFromV2Unreadable_FallsBackToV1Summary()
        {
            // Not an RA error: a proxy or captive portal answering for api.retroachievements.org.
            ra.Fail("/v2/users/" + FakeRa.UserName, 200, times: 1, body: "<html>Sign in to the network</html>");

            await Poll();

            Assert.That(tracker.PollError, Is.Null);
            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.EqualTo(1));
            Assert.That(tracker.User.TotalPoints, Is.EqualTo(ra.Points));
        }

        [Test]
        public async Task UserFromV2_HasTheGameBeingPlayed_AndItsPicturePath()
        {
            await Poll();

            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.Zero, "precondition: the user came from v2");
            Assert.That(tracker.User.LastGameID, Is.EqualTo(228));
            Assert.That(tracker.User.UserPic, Is.EqualTo("/UserPic/" + FakeRa.UserName + ".png"));
        }

        [Test]
        public async Task UserRateLimitedOnV2_DoesNotSpendV1Calls()
        {
            ra.Fail("/v2/users/" + FakeRa.UserName, 429, times: 1, retryAfterSeconds: 120);

            await Poll();

            Assert.That(ra.CallsTo("API_GetUserSummary"), Is.Zero);
            Assert.That(tracker.PollError, Is.EqualTo("RA API error 429."));
            Assert.That(tracker.NextPollSeconds, Is.EqualTo(120));
        }

        [Test]
        public async Task WrongApiKey_IsAnApiErrorAndBacksOff()
        {
            tracker.Start(Client("wrong-key"));

            await Poll();

            Assert.That(tracker.PollError, Is.EqualTo("RA API error 401."));
            Assert.That(tracker.User, Is.Null);
            Assert.That(tracker.NextPollSeconds, Is.EqualTo(60));
        }

        [Test]
        public async Task NothingPlayedYet_DoesNothing()
        {
            ra.CurrentGameId = null;

            Assert.That(await Poll(), Is.True);

            Assert.That(tracker.PollError, Is.Null);
            Assert.That(tracker.Game, Is.Null);
            Assert.That(updates, Is.Empty);
        }

        [Test]
        public async Task ProgressResetOnRa_NewUnlocksShowWithoutAlerting()
        {
            smw.Core.Achievements.Take(2).ToList().ForEach(x => ra.Unlock(x, atUtc: DateTime.UtcNow.AddDays(-3)));
            await Poll();

            // A day away: the player reset the game on the site and has one unlock since. The reload shows it, but
            // the unlock count is below its highest this session, so it doesn't alert.
            smw.Core.Achievements.ForEach(x => x.Hardcore = x.Softcore = null);
            ra.Unlock(smw.Core.Achievements[3]);
            await Poll(1500);

            Assert.That(Last.Unlocked.Select(x => x.Id), Is.EqualTo(new[] { smw.Core.Achievements[3].Id }));
            Assert.That(Last.Alerts, Is.Empty);
        }

        [Test]
        public async Task ManualUnlock_IsDetectedLikeARealOne()
        {
            await Poll();

            Achievement achievement = tracker.Game.Sets[2].Achievements[1];
            achievement.DateEarned = DateTime.Now;
            Progress progress = tracker.Detect(true);

            Assert.That(progress.Alerts.Select(x => x.Id), Is.EqualTo(new[] { achievement.Id }));
            Assert.That(progress.NewGame, Is.False);
        }

        [Test]
        public async Task ManualSearch_TracksTheGameCoreOnly()
        {
            ra.Unlock(smw.Core.Achievements[0]);
            RetroAchievementAPIClient api = Client();
            tracker.Start(api);
            GameInfo game = await api.GetGameInfoExtended(228);
            game.Achievements.ForEach(x => x.GameId = (int)game.Id);
            tracker.Track(game);

            Progress progress = tracker.Detect(false);

            Assert.That(progress.NewGame, Is.True);
            Assert.That(tracker.AllAchievements, Has.Count.EqualTo(4));
            Assert.That(tracker.AllAchievements.Any(x => x.DateEarned.HasValue), Is.False, "the extended game has no progress");
        }

        [Test]
        public void Start_ClearsTheSession()
        {
            tracker.Start(Client());

            Assert.That(tracker.Game, Is.Null);
            Assert.That(tracker.User, Is.Null);
            Assert.That(tracker.PollError, Is.Null);
            Assert.That(tracker.NextPollSeconds, Is.EqualTo(Constants.POLL_SECONDS));
        }
    }
}
