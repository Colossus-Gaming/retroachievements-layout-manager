using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;

namespace Retro_Achievement_Tracker
{
    // A non-success answer from RA. RetryAfterSeconds is set when the server says how long to wait (429).
    class RAApiException : Exception
    {
        public int StatusCode { get; }
        public int RetryAfterSeconds { get; }

        public RAApiException(HttpResponseMessage response) : base("RA backend responding with errors: " + (int)response.StatusCode)
        {
            StatusCode = (int)response.StatusCode;

            RetryConditionHeaderValue retryAfter = response.Headers.RetryAfter;
            if (retryAfter?.Delta != null)
                RetryAfterSeconds = (int)Math.Ceiling(retryAfter.Delta.Value.TotalSeconds);
            else if (retryAfter?.Date != null)
                RetryAfterSeconds = Math.Max(0, (int)Math.Ceiling((retryAfter.Date.Value - DateTimeOffset.UtcNow).TotalSeconds));
        }
    }

    class RetroAchievementAPIClient
    {
        private static readonly HttpClient client = new HttpClient();

        // Sets and their achievement definitions per game, for as long as tracking runs (Start makes a new client):
        // they change far less often than anyone switches games, and re-fetching them is most of the v2 traffic.
        private readonly Dictionary<long, List<AchievementSet>> SetsCache = new Dictionary<long, List<AchievementSet>>();

        public void ForgetSets(long gameId) => SetsCache.Remove(gameId);

        private readonly string UserName;
        private readonly string ApiKey;
        private readonly string V1Url;
        // v2 (JSON:API) lives on its own host and takes the same web API key in a header.
        private readonly Uri V2Url;

        // serverUrl is for tests: one mock server that answers both v1 (/API/...) and v2 (/v2/...).
        public RetroAchievementAPIClient(string username, string apiKey, string serverUrl = null)
        {
            UserName = username;
            ApiKey = apiKey;
            V1Url = serverUrl ?? Constants.RETRO_ACHIEVEMENTS_URL;
            V2Url = new Uri(serverUrl != null ? serverUrl + "/v2/" : Constants.RETRO_ACHIEVEMENTS_V2_URL);

            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true
            };
        }

        private async Task<string> GetV1(string format, params object[] args)
        {
            HttpResponseMessage httpResponseMessage = await client.GetAsync(string.Format(V1Url + format, args));

            if (!httpResponseMessage.IsSuccessStatusCode)
            {
                throw new RAApiException(httpResponseMessage);
            }
            return await httpResponseMessage.Content.ReadAsStringAsync();
        }

        private async Task<JObject> GetV2(string relativeUrl)
        {
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, new Uri(V2Url, relativeUrl)))
            {
                request.Headers.Add("X-API-Key", ApiKey);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.api+json"));

                HttpResponseMessage response = await client.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    throw new RAApiException(response);
                }
                return JObject.Parse(await response.Content.ReadAsStringAsync());
            }
        }

        public async Task<UserSummary> GetUserSummary()
        {
            return JsonConvert.DeserializeObject<UserSummary>(await GetV1(Constants.RETRO_ACHIEVEMENTS_API_GET_USER, UserName, ApiKey, UserName));
        }
        public async Task<GameInfo> GetGameInfoAndProgress(long gameId)
        {
            return JsonConvert.DeserializeObject<GameInfo>(await GetV1(Constants.RETRO_ACHIEVEMENTS_API_GET_GAME, UserName, ApiKey, UserName, gameId));
        }
        public async Task<GameInfo> GetGameInfoExtended(long gameId)
        {
            return JsonConvert.DeserializeObject<GameInfo>(await GetV1(Constants.RETRO_ACHIEVEMENTS_API_GET_GAME_EXTENDED, UserName, ApiKey, gameId));
        }
        public async Task<List<GameInfo>> GetRecentlyPlayedGames()
        {
            return JsonConvert.DeserializeObject<List<GameInfo>>(await GetV1(Constants.RETRO_ACHIEVEMENTS_API_GET_RECENTLY_PLAYED, UserName, ApiKey, UserName));
        }
        // Hardcore unlocks from the last `minutes` minutes, across every set (subset unlocks report the subset's
        // own game id, so match them by achievement id). Softcore is dropped: the tracker counts hardcore only.
        public async Task<List<Achievement>> GetRecentAchievements(int minutes)
        {
            JArray unlocks = JArray.Parse(await GetV1(Constants.RETRO_ACHIEVEMENTS_API_GET_RECENT_ACHIEVEMENTS, UserName, ApiKey, UserName, minutes));

            return unlocks
                .Where(x => (int?)x["HardcoreMode"] == 1)
                .Select(x => x.ToObject<Achievement>())
                .ToList();
        }
        // Points, rank, motto and Rich Presence. v2 answers in about 0.3 s where v1's API_GetUserSummary takes over
        // 10, so v1 is only the fallback for when v2 refuses or can't be reached.
        public async Task<UserSummary> GetUser()
        {
            JToken user;
            try
            {
                user = (await GetV2("users/" + Uri.EscapeDataString(UserName))).SelectToken("data.attributes");
            }
            catch (Exception e) when (!(e is RAApiException api && api.StatusCode == 429))
            {
                // Not on a 429: the caller has to wait out v2's Retry-After rather than spend v1 calls meanwhile.
                return await GetUserSummary();
            }

            if (user == null || user.Type != JTokenType.Object)
            {
                return await GetUserSummary();
            }

            return new UserSummary
            {
                UserName = (string)user["displayName"] ?? UserName,
                // v1's path, which RA serves every avatar from.
                UserPic = "/UserPic/" + ((string)user["displayName"] ?? UserName) + ".png",
                Motto = (string)user["motto"],
                RichPresenceMsg = (string)user["richPresence"],
                TotalPoints = (int?)user["pointsHardcore"] ?? 0,
                TotalTruePoints = (int?)user["pointsWeighted"] ?? 0,
                Rank = (int?)user["rankHardcore"] ?? 0
            };
        }

        // All achievement sets of a game, core first, with subset achievement definitions filled in (core
        // achievements come from API_GetGameInfoAndUserProgress instead). v1 has no notion of sets, so this is v2:
        // one call for the set list, plus ceil(total/100) pages of definitions only when the game has subsets.
        public async Task<List<AchievementSet>> GetAchievementSets(long gameId)
        {
            if (SetsCache.TryGetValue(gameId, out List<AchievementSet> cached))
            {
                return cached;
            }

            JObject game = await GetV2("games/" + gameId + "?include=achievementSets");

            List<AchievementSet> sets = new List<AchievementSet>();
            foreach (JToken resource in game["included"] ?? new JArray())
            {
                if ((string)resource["type"] != "achievement-sets")
                    continue;

                JToken attributes = resource["attributes"];
                // "types" says what role the set plays for each game it is attached to; we want this game's.
                JToken role = (attributes["types"] ?? new JArray()).FirstOrDefault(x => (long?)x["gameId"] == gameId);

                sets.Add(new AchievementSet
                {
                    Id = int.Parse((string)resource["id"]),
                    Title = (string)attributes["title"],
                    Type = (string)role?["type"] ?? "core",
                    BadgeUri = (string)attributes["badgeUrl"]
                });
            }

            Dictionary<int, AchievementSet> subsets = sets.Where(x => !x.IsCore).ToDictionary(x => x.Id);

            for (int page = 1; subsets.Count > 0; page++)
            {
                JObject document = await GetV2("achievements?filter[gameId]=" + gameId + "&include=achievementSet&page[size]=100&page[number]=" + page);

                foreach (JToken resource in document["data"] ?? new JArray())
                {
                    string setId = (string)resource["relationships"]?["achievementSet"]?["data"]?["id"];

                    if (setId != null && subsets.TryGetValue(int.Parse(setId), out AchievementSet set))
                    {
                        JToken attributes = resource["attributes"];

                        set.Achievements.Add(new Achievement
                        {
                            Id = int.Parse((string)resource["id"]),
                            GameId = (int)gameId,
                            Title = (string)attributes["title"],
                            Description = (string)attributes["description"],
                            Points = (int?)attributes["points"] ?? 0,
                            TrueRatio = (int?)attributes["pointsWeighted"] ?? 0,
                            BadgeUri = (string)attributes["badgeUrl"],
                            DisplayOrder = (int?)attributes["orderColumn"] ?? 0,
                            SetId = set.Id,
                            SetTitle = set.Title,
                            SetType = set.Type
                        });
                    }
                }

                int lastPage = (int?)document["meta"]?["page"]?["lastPage"] ?? page;
                if (page >= lastPage || page >= 20)
                    break;
            }

            sets = sets.OrderBy(x => x.IsCore ? 0 : 1).ToList();
            SetsCache[gameId] = sets;
            return sets;
        }

        // Hardcore unlock times (UTC, same form as v1 dates) for one set, keyed by achievement id. v2 can't filter
        // a base game's unlocks down to its subsets by game id, only by set id.
        public async Task<Dictionary<int, DateTime>> GetSetUnlocks(int setId)
        {
            Dictionary<int, DateTime> unlocks = new Dictionary<int, DateTime>();

            for (int page = 1; ; page++)
            {
                JObject document = await GetV2("users/" + Uri.EscapeDataString(UserName) + "/player-achievements?filter[achievementSetId]=" + setId + "&page[size]=100&page[number]=" + page);

                foreach (JToken resource in document["data"] ?? new JArray())
                {
                    JToken hardcoreAt = resource["attributes"]?["unlockedHardcoreAt"];
                    string achievementId = (string)resource["relationships"]?["achievement"]?["data"]?["id"];

                    if (achievementId != null && hardcoreAt != null && hardcoreAt.Type != JTokenType.Null)
                    {
                        unlocks[int.Parse(achievementId)] = DateTime.SpecifyKind(((DateTime)hardcoreAt).ToUniversalTime(), DateTimeKind.Unspecified);
                    }
                }

                int lastPage = (int?)document["meta"]?["page"]?["lastPage"] ?? page;
                if (page >= lastPage || page >= 20)
                    return unlocks;
            }
        }
    }
}
