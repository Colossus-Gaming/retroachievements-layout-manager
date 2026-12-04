using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Retro_Achievement_Tracker
{
    // What one look at the tracked game's unlocks found.
    class Progress
    {
        // A game newly tracked: show it, alert nothing.
        public bool NewGame;
        // Sets arrived after the game: the windows need them although nothing was unlocked.
        public bool Refresh;
        // Every unlock not seen before, oldest first.
        public List<Achievement> Unlocked = new List<Achievement>();
        // The unlocks to alert: all of Unlocked, unless the unlock count is below its highest yet (progress reset).
        public List<Achievement> Alerts = new List<Achievement>();
        // Sets those alerts completed, each as the game seen through it (the core set completing is the game's mastery).
        public List<GameInfo> Mastered = new List<GameInfo>();
    }

    // The tracking loop, without the UI: polls RA, keeps the game with every achievement set, and reports what
    // changed through events, raised on the thread that awaits Poll.
    class Tracker
    {
        public RetroAchievementAPIClient Api { get; private set; }
        public UserSummary User { get; private set; }
        // The whole game: core list plus every set.
        public GameInfo Game { get; private set; }

        public string PollError { get; private set; }
        public int BackoffSeconds { get; private set; }
        public int NextPollSeconds => BackoffSeconds > 0 ? BackoffSeconds : Constants.POLL_SECONDS;

        public Func<DateTime> UtcNow = () => DateTime.UtcNow;

        public event Action<string> Status;
        public event Action UserUpdated;
        public event Action<Progress> GameUpdated;

        private HashSet<int> OldUnlockedIds;
        private int MaxCheevoCount;
        private DateTime LastPollUtc;
        private DateTime SetsRetryUtc;
        private bool RankStale;
        private DateTime UserFetchedUtc;

        public List<Achievement> AllAchievements => Game?.Sets != null
            ? Game.Sets.SelectMany(x => x.Achievements).ToList()
            : Game?.Achievements ?? new List<Achievement>();

        // A new session. The game and user load again on the first poll: unlocks made while stopped are outside the
        // recent-unlocks window, and the username may have changed.
        public void Start(RetroAchievementAPIClient api)
        {
            Api = api;
            Game = null;
            User = null;
            BackoffSeconds = 0;
            PollError = null;
        }

        // Tracks a game loaded elsewhere (manual search). Without set data it is core-only.
        public void Track(GameInfo game)
        {
            Game = game;
        }

        // One poll. Never gives up on an API error (#38): it waits, honouring Retry-After on a 429, and doubles the
        // wait up to 5 minutes while errors continue. False if Start ran while the poll waited: its results belong to
        // the old session, which the caller drops.
        public async Task<bool> Poll()
        {
            RetroAchievementAPIClient api = Api;
            try
            {
                await PollOnce(api);

                PollError = null;
                BackoffSeconds = 0;
            }
            catch (Exception) when (api != Api)
            {
                return false;
            }
            catch (Exception ex)
            {
                RAApiException apiException = ex as RAApiException;

                BackoffSeconds = Math.Max(apiException?.RetryAfterSeconds ?? 0, Math.Min(300, BackoffSeconds == 0 ? 60 : BackoffSeconds * 2));
                PollError = apiException != null ? "RA API error " + apiException.StatusCode + "." : "Can't reach RA.";

                Console.WriteLine(ex);
            }
            return true;
        }

        // Steady state is two small v1 calls (current game, recent hardcore unlocks), plus the user once a minute for
        // Rich Presence; unlocks are applied from that
        // answer instead of re-fetching the game, which is only loaded when it changes.
        private async Task PollOnce(RetroAchievementAPIClient api)
        {
            DateTime pollStartUtc = UtcNow();

            List<GameInfo> previouslyPlayed = await api.GetRecentlyPlayedGames();
            EnsureCurrent(api);

            if (User == null)
            {
                Status?.Invoke(Constants.RETRO_ACHIEVEMENTS_LABEL_MSG_UPDATING_USER_INFO);
                await RefreshUser(api, previouslyPlayed.FirstOrDefault()?.Id ?? 0);
            }

            if (previouslyPlayed.Count == 0)
                return;

            long gameId = previouslyPlayed[0].Id;
            bool sameGame = Game != null && Game.Id == gameId;
            bool changed = !sameGame;
            bool refresh = false;

            if (!sameGame)
            {
                await LoadGame(api, gameId);
            }
            else
            {
                bool hadSets = Game.Sets != null;

                // The window reaches back to the last good poll, so a backoff never loses an unlock. Past what RA
                // will return (a day), re-load the game instead; the diff against OldUnlockedIds still alerts.
                int minutes = (int)Math.Ceiling((pollStartUtc - LastPollUtc).TotalMinutes) + 1;
                List<Achievement> recent = minutes > 1440 ? null : await api.GetRecentAchievements(minutes);
                EnsureCurrent(api);
                bool? applied = recent == null ? null : ApplyUnlocks(recent);

                if (applied == null)
                {
                    // Or an unlock no known set has: achievements were published mid-session, so drop the cached sets.
                    api.ForgetSets(gameId);
                    await LoadGame(api, gameId);
                    applied = true;
                }
                changed = applied.Value;

                if (Game.Sets == null && UtcNow() >= SetsRetryUtc)
                {
                    await LoadSets(api, Game);
                    EnsureCurrent(api);
                }

                // The sets came back (retry or reload) or were lost (a reload v2 failed).
                if (hadSets != (Game.Sets != null))
                {
                    // Subset unlocks that arrive with the sets happened earlier, except this poll's: show them, don't alert them.
                    HashSet<int> recentIds = new HashSet<int>((recent ?? new List<Achievement>()).Select(x => x.Id));
                    OldUnlockedIds?.UnionWith(AllAchievements.Where(x => x.IsSubset && x.DateEarned.HasValue && !recentIds.Contains(x.Id)).Select(x => x.Id));

                    // The unlock count now covers other sets: count from the known unlocks in view, so neither a new
                    // unlock nor old ones read as a progress reset.
                    MaxCheevoCount = AllAchievements.Count(x => x.DateEarned.HasValue && OldUnlockedIds?.Contains(x.Id) == true);
                    changed = refresh = true;
                }
            }

            if (changed)
            {
                Progress progress = Detect(sameGame);
                progress.Refresh = refresh;

                Raise(() => GameUpdated?.Invoke(progress));

                // Rank and points only move with unlocks.
                if (progress.Unlocked.Count > 0)
                    RankStale = true;
            }

            // Rich Presence changes on its own, but emulators send it every two minutes: the user is fetched for it at
            // most once a minute, whether or not anything shows it (the stream label needs it too).
            if (RankStale || pollStartUtc - UserFetchedUtc >= TimeSpan.FromMinutes(1))
                await RefreshUser(api, gameId);

            LastPollUtc = pollStartUtc;
        }

        // Diffs the game's unlocks, every set included, against the last look. Unlocks of a game seen for the first
        // time are its history, not news.
        public Progress Detect(bool sameGame)
        {
            Progress progress = new Progress();
            List<Achievement> allUnlocked = AllAchievements.FindAll(x => x.DateEarned.HasValue);

            if (sameGame && OldUnlockedIds != null)
            {
                progress.Unlocked = allUnlocked.FindAll(x => !OldUnlockedIds.Contains(x.Id));
                progress.Unlocked.Sort();

                if (progress.Unlocked.Count > 0 && allUnlocked.Count > MaxCheevoCount)
                {
                    MaxCheevoCount = allUnlocked.Count;
                    progress.Alerts = progress.Unlocked.ToList();

                    foreach (AchievementSet set in Game.Sets ?? new List<AchievementSet> { new AchievementSet { Achievements = Game.Achievements } })
                    {
                        if (set.IsComplete && set.Achievements.Exists(x => progress.Alerts.Contains(x)))
                            progress.Mastered.Add(Game.ForSet(set));
                    }
                }
            }
            else
            {
                progress.NewGame = true;
                MaxCheevoCount = allUnlocked.Count;
            }

            OldUnlockedIds = new HashSet<int>(allUnlocked.Select(x => x.Id));
            return progress;
        }

        private void EnsureCurrent(RetroAchievementAPIClient api)
        {
            if (api != Api)
                throw new OperationCanceledException("Tracking restarted during the poll.");
        }

        private async Task RefreshUser(RetroAchievementAPIClient api, long gameId)
        {
            UserSummary user = await api.GetUser();
            EnsureCurrent(api);

            // v2's user has no last game: it is the one being played.
            if (user.LastGameID == 0)
                user.LastGameID = (int)gameId;

            User = user;
            UserFetchedUtc = UtcNow();
            RankStale = false;

            Raise(UserUpdated);
        }

        // A window failing to show the news is not RA failing: it must not back polling off.
        private static void Raise(Action handlers)
        {
            try
            {
                handlers?.Invoke();
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        // Built aside and only then made the tracked game, so a poll dropped half-way leaves Game alone.
        private async Task LoadGame(RetroAchievementAPIClient api, long gameId)
        {
            Status?.Invoke(Constants.RETRO_ACHIEVEMENTS_LABEL_MSG_UPDATING_GAME_INFO);

            GameInfo game = await api.GetGameInfoAndProgress(gameId);
            game.Achievements = game.Achievements ?? new List<Achievement>();
            game.Achievements.ForEach(x =>
            {
                x.GameId = (int)game.Id;
                x.GameTitle = game.Title;
            });

            await LoadSets(api, game);
            EnsureCurrent(api);

            Game = game;
        }

        // Attaches every achievement set (v2) to the game. If v2 fails the game is tracked core-only, as before
        // subsets existed, and this is retried at most every 5 minutes.
        private async Task LoadSets(RetroAchievementAPIClient api, GameInfo game)
        {
            try
            {
                List<AchievementSet> sets = await api.GetAchievementSets(game.Id);

                if (!sets.Any(x => x.IsCore))
                {
                    game.Sets = null;
                    return;
                }

                foreach (AchievementSet set in sets)
                {
                    if (set.IsCore)
                    {
                        set.Achievements = game.Achievements;
                        set.Achievements.ForEach(x => x.SetId = set.Id);
                        continue;
                    }

                    Dictionary<int, DateTime> unlocks = await api.GetSetUnlocks(set.Id);

                    foreach (Achievement achievement in set.Achievements)
                    {
                        achievement.GameTitle = game.Title;
                        achievement.DateEarned = unlocks.TryGetValue(achievement.Id, out DateTime unlockedAt) ? unlockedAt : (DateTime?)null;
                    }
                }

                game.Sets = sets;
            }
            catch (Exception ex)
            {
                game.Sets = null;
                SetsRetryUtc = UtcNow().AddMinutes(5);

                Console.WriteLine(ex);
            }
        }

        // Marks recent hardcore unlocks as earned. True if anything changed; null if an unlock of this game isn't in
        // any known set, so the game has to be re-fetched.
        private bool? ApplyUnlocks(List<Achievement> recent)
        {
            Dictionary<int, Achievement> known = new Dictionary<int, Achievement>();
            AllAchievements.ForEach(x => known[x.Id] = x);

            bool changed = false;

            foreach (Achievement unlock in recent)
            {
                if (known.TryGetValue(unlock.Id, out Achievement achievement))
                {
                    if (!achievement.DateEarned.HasValue)
                    {
                        achievement.DateEarned = unlock.DateEarned;
                        changed = true;
                    }
                }
                else if (unlock.GameId == Game.Id || (unlock.GameTitle != null && unlock.GameTitle.StartsWith(Game.Title + " [Subset")))
                {
                    return null;
                }
            }
            return changed;
        }
    }
}
