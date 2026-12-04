using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using WireMock;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using WireMock.Types;
using WireMock.Util;

namespace Retro_Achievement_Tracker.Tests.Support
{
    public class FakeAchievement
    {
        public int Id;
        public string Title;
        public string Description;
        public int Points = 5;
        public int TrueRatio = 10;
        public int DisplayOrder;
        public DateTime? Hardcore;
        public DateTime? Softcore;
    }

    public class FakeSet
    {
        public int Id;
        public string Title;
        // core, bonus, specialty or exclusive: the role the set plays for the base game.
        public string Type = "core";
        // A subset's own game id (what v1 reports for its unlocks); the base game's id for the core set.
        public long GameId;
        public List<FakeAchievement> Achievements = new List<FakeAchievement>();
    }

    public class FakeGame
    {
        public long Id;
        public string Title;
        public int ConsoleId = 3;
        public string Developer = "Test Developer";
        public string Publisher = "Test Publisher";
        public string Genre = "Platformer";
        public string Released = "1994-03-19";
        public FakeSet Core;
        public List<FakeSet> Subsets = new List<FakeSet>();
        public IEnumerable<FakeSet> Sets => new[] { Core }.Concat(Subsets);
        public IEnumerable<FakeAchievement> All => Sets.SelectMany(x => x.Achievements);
        public FakeAchievement this[int id] => All.First(x => x.Id == id);
    }

    // A stand-in for RetroAchievements: one user and their games, served over HTTP with the v1 and v2 response shapes
    // the app reads. Tests change the state (unlock, switch game, fail an endpoint) and every endpoint agrees.
    public sealed class FakeRa : IDisposable
    {
        public const string UserName = "TestUser";
        public const string ApiKey = "test-api-key";

        public readonly WireMockServer Server;
        public string Url => Server.Url;

        public int Points = 1000;
        public int TruePoints = 2500;
        public int Rank = 42;
        public string Motto = "Test motto";
        public string RichPresence = "Exploring World 1";
        public string AppVersion = "1.28.1.0";

        public readonly Dictionary<long, FakeGame> Games = new Dictionary<long, FakeGame>();
        public long? CurrentGameId;

        private int nextAchievementId = 1000;
        private int nextSetId = 500;
        private readonly object state = new object();
        private readonly List<Fault> faults = new List<Fault>();
        private readonly ConcurrentQueue<string> calls = new ConcurrentQueue<string>();

        private class Fault
        {
            public string Path;
            public int Status;
            public int? RetryAfter;
            public string Body;
            public int Remaining;
            public ManualResetEventSlim Gate;
        }

        public FakeRa()
        {
            Server = WireMockServer.Start();

            Map("/API/API_GetUserSummary.php", V1(UserSummary));
            Map("/API/API_GetUserRecentlyPlayedGames.php", V1(RecentlyPlayed));
            Map("/API/API_GetUserRecentAchievements.php", V1(RecentAchievements));
            Map("/API/API_GetGameInfoAndUserProgress.php", V1(q => GameInfo(long.Parse(q("g")), true)));
            Map("/API/API_GetGameExtended.php", V1(q => GameInfo(long.Parse(q("i")), false)));
            Map("/v2/users/" + UserName, V2(q => User()));
            Map("/v2/games/*", V2Path(GameSets));
            Map("/v2/achievements", V2(AchievementsPage));
            Map("/v2/users/" + UserName + "/player-achievements", V2(PlayerAchievements));
            Map("/update.xml", req => Text(200, "<?xml version=\"1.0\" encoding=\"UTF-8\"?><item><version>" + AppVersion + "</version><url>" + Url + "/update.zip</url><mandatory>false</mandatory></item>", "application/xml"));
            Server.Given(Request.Create().WithPath(new WireMock.Matchers.WildcardMatcher("*.png")).UsingGet())
                .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "image/png").WithBody(Png));
        }

        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;

            lock (state)
            {
                faults.ForEach(x => x.Gate?.Set());
            }
            Server.Stop();
        }

        // ---- State -----------------------------------------------------------------------------------------------

        // A game with `core` core achievements and the given subsets ("bonus", title, count).
        public FakeGame AddGame(long id, string title, int core, params (string type, string title, int count)[] subsets)
        {
            lock (state)
            {
                FakeGame game = new FakeGame { Id = id, Title = title };
                game.Core = NewSet(game.Id, "core", title, core);

                long subsetGameId = id * 10;
                foreach ((string type, string subsetTitle, int count) in subsets)
                {
                    game.Subsets.Add(NewSet(++subsetGameId, type, subsetTitle, count));
                }

                Games[id] = game;
                if (CurrentGameId == null)
                    CurrentGameId = id;
                return game;
            }
        }

        private FakeSet NewSet(long gameId, string type, string title, int count)
        {
            FakeSet set = new FakeSet { Id = ++nextSetId, Type = type, Title = title, GameId = gameId };
            for (int i = 0; i < count; i++)
            {
                int id = ++nextAchievementId;
                set.Achievements.Add(new FakeAchievement
                {
                    Id = id,
                    Title = title + " achievement " + (i + 1),
                    Description = "Description of " + id,
                    Points = 5 + i,
                    TrueRatio = 10 + i,
                    DisplayOrder = i + 1
                });
            }
            return set;
        }

        // Publishes a new core achievement mid-session.
        public FakeAchievement Publish(FakeGame game)
        {
            lock (state)
            {
                FakeAchievement achievement = new FakeAchievement { Id = ++nextAchievementId, Title = "New achievement", Description = "Added later", DisplayOrder = 99 };
                game.Core.Achievements.Add(achievement);
                return achievement;
            }
        }

        public void Unlock(FakeAchievement achievement, bool hardcore = true, DateTime? atUtc = null)
        {
            lock (state)
            {
                DateTime at = Truncate(atUtc ?? DateTime.UtcNow);
                achievement.Softcore = achievement.Softcore ?? at;
                if (hardcore)
                    achievement.Hardcore = at;
            }
        }

        // The next `times` requests whose path contains `path` fail with `status` (and `body`, if given).
        public void Fail(string path, int status, int times = int.MaxValue, int? retryAfterSeconds = null, string body = null)
        {
            lock (state)
            {
                faults.Add(new Fault { Path = path, Status = status, Remaining = times, RetryAfter = retryAfterSeconds, Body = body });
            }
        }

        // Requests whose path contains `path` wait until the returned gate is set.
        public ManualResetEventSlim Hold(string path)
        {
            ManualResetEventSlim gate = new ManualResetEventSlim(false);
            lock (state)
            {
                faults.Add(new Fault { Path = path, Gate = gate, Remaining = int.MaxValue });
            }
            return gate;
        }

        public void Heal()
        {
            lock (state)
            {
                faults.ForEach(x => x.Gate?.Set());
                faults.Clear();
            }
        }

        // ---- Request log -----------------------------------------------------------------------------------------

        // Every request so far, as path?query.
        public IReadOnlyList<string> Calls => calls.ToList();

        public int CallsTo(string pathFragment) => calls.Count(x => x.Contains(pathFragment));

        public void ClearCalls()
        {
            while (calls.TryDequeue(out _)) { }
        }

        // ---- Endpoints -------------------------------------------------------------------------------------------

        private void Map(string path, Func<IRequestMessage, ResponseMessage> handler)
        {
            Server.Given(Request.Create().WithPath(path).UsingGet())
                .RespondWith(Response.Create().WithCallback(req =>
                {
                    calls.Enqueue(req.Path + (string.IsNullOrEmpty(req.RawQuery) ? "" : "?" + Uri.UnescapeDataString(req.RawQuery.TrimStart('?'))));

                    Fault fault;
                    lock (state)
                    {
                        fault = faults.FirstOrDefault(x => x.Remaining > 0 && req.Path.Contains(x.Path));
                        if (fault != null && fault.Gate == null)
                            fault.Remaining--;
                    }
                    if (fault?.Gate != null)
                    {
                        fault.Gate.Wait(TimeSpan.FromSeconds(30));
                    }
                    else if (fault != null)
                    {
                        ResponseMessage failed = Text(fault.Status, fault.Body ?? "{\"message\":\"fake failure\"}", "application/json");
                        if (fault.RetryAfter != null)
                            failed.AddHeader("Retry-After", fault.RetryAfter.Value.ToString(CultureInfo.InvariantCulture));
                        return failed;
                    }

                    lock (state)
                    {
                        return handler(req);
                    }
                }));
        }

        private static string Query(IRequestMessage req, string key)
        {
            if (req.Query == null)
                return null;
            foreach (KeyValuePair<string, WireMockList<string>> pair in req.Query)
            {
                if (pair.Key == key || Uri.UnescapeDataString(pair.Key) == key)
                    return pair.Value.FirstOrDefault();
            }
            return null;
        }

        private static string Header(IRequestMessage req, string name)
        {
            return req.Headers?.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        }

        // v1 authenticates with the y= query parameter and answers 401 to a wrong key.
        private Func<IRequestMessage, ResponseMessage> V1(Func<Func<string, string>, object> body)
        {
            return req => Query(req, "y") != ApiKey
                ? Text(401, "{\"message\":\"Unauthenticated.\"}", "application/json")
                : Json(body(key => Query(req, key)));
        }

        private Func<IRequestMessage, ResponseMessage> V1(Func<object> body) => V1(q => body());

        // v2 authenticates with the X-API-Key header.
        private Func<IRequestMessage, ResponseMessage> V2(Func<Func<string, string>, object> body)
        {
            return req => Header(req, "X-API-Key") != ApiKey
                ? Text(401, "{\"errors\":[{\"status\":\"401\",\"title\":\"Unauthorized\"}]}", "application/vnd.api+json")
                : Json(body(key => Query(req, key)), "application/vnd.api+json");
        }

        private Func<IRequestMessage, ResponseMessage> V2Path(Func<string, Func<string, string>, object> body)
        {
            return req => V2(q => body(req.Path, q))(req);
        }

        private object UserSummary() => new
        {
            LastActivity = new { User = UserName },
            Motto,
            RichPresenceMsg = RichPresence,
            TotalPoints = Points,
            TotalTruePoints = TruePoints,
            Rank,
            LastGameID = CurrentGameId ?? 0,
            UserPic = "/UserPic/" + UserName + ".png"
        };

        private object User() => new
        {
            data = new
            {
                type = "users",
                id = "01TESTULID",
                attributes = new
                {
                    displayName = UserName,
                    motto = Motto,
                    richPresence = RichPresence,
                    pointsHardcore = Points,
                    pointsWeighted = TruePoints,
                    rankHardcore = Rank
                }
            }
        };

        private object RecentlyPlayed()
        {
            if (CurrentGameId == null || !Games.TryGetValue(CurrentGameId.Value, out FakeGame game))
                return new object[0];

            return new[] { new { GameID = game.Id, game.Title, ConsoleID = game.ConsoleId, LastPlayed = V1Date(DateTime.UtcNow) } };
        }

        private object RecentAchievements(Func<string, string> q)
        {
            DateTime since = DateTime.UtcNow.AddMinutes(-int.Parse(q("m")));

            return Games.Values
                .SelectMany(game => game.Sets.SelectMany(set => set.Achievements
                    .Where(a => (a.Hardcore ?? a.Softcore) >= since)
                    .Select(a => new
                    {
                        Date = V1Date(a.Hardcore ?? a.Softcore.Value),
                        HardcoreMode = a.Hardcore.HasValue ? 1 : 0,
                        AchievementID = a.Id,
                        a.Title,
                        a.Description,
                        a.Points,
                        a.TrueRatio,
                        BadgeName = a.Id.ToString(CultureInfo.InvariantCulture),
                        GameID = set.GameId,
                        GameTitle = set.Type == "core" ? game.Title : game.Title + " [Subset - " + set.Title + "]"
                    })))
                .OrderByDescending(x => x.Date)
                .ToArray();
        }

        private object GameInfo(long id, bool withProgress)
        {
            FakeGame game = Games[id];

            Dictionary<string, object> achievements = game.Core.Achievements.ToDictionary(
                a => a.Id.ToString(CultureInfo.InvariantCulture),
                a => (object)new Dictionary<string, object>
                {
                    ["ID"] = a.Id,
                    ["Title"] = a.Title,
                    ["Description"] = a.Description,
                    ["Points"] = a.Points,
                    ["TrueRatio"] = a.TrueRatio,
                    ["BadgeName"] = a.Id.ToString(CultureInfo.InvariantCulture),
                    ["DisplayOrder"] = a.DisplayOrder,
                    ["DateEarned"] = withProgress && a.Softcore.HasValue ? V1Date(a.Softcore.Value) : null,
                    ["DateEarnedHardcore"] = withProgress && a.Hardcore.HasValue ? V1Date(a.Hardcore.Value) : null
                });

            return new
            {
                ID = game.Id,
                game.Title,
                ConsoleID = game.ConsoleId,
                ImageIcon = "/Images/" + game.Id + "-icon.png",
                ImageTitle = "/Images/" + game.Id + "-title.png",
                ImageIngame = "/Images/" + game.Id + "-ingame.png",
                ImageBoxArt = "/Images/" + game.Id + "-box.png",
                game.Publisher,
                game.Developer,
                game.Genre,
                game.Released,
                Achievements = achievements
            };
        }

        private object GameSets(string path, Func<string, string> q)
        {
            long id = long.Parse(path.Substring(path.LastIndexOf('/') + 1));
            FakeGame game = Games[id];

            return new
            {
                data = new { type = "games", id = id.ToString(CultureInfo.InvariantCulture), attributes = new { title = game.Title } },
                included = game.Sets.Select(set => new
                {
                    type = "achievement-sets",
                    id = set.Id.ToString(CultureInfo.InvariantCulture),
                    attributes = new
                    {
                        title = set.Title,
                        badgeUrl = Url + "/Images/set-" + set.Id + ".png",
                        // A subset is its own game's core set, attached to the base game in its subset role.
                        types = set.Type == "core"
                            ? new object[] { new { gameId = game.Id, type = "core" } }
                            : new object[] { new { gameId = set.GameId, type = "core" }, new { gameId = game.Id, type = set.Type } }
                    }
                }).ToArray()
            };
        }

        private object AchievementsPage(Func<string, string> q)
        {
            FakeGame game = Games[long.Parse(q("filter[gameId]"))];
            var all = game.Sets.SelectMany(set => set.Achievements.Select(a => new { set, a })).ToList();

            return Page(all, q, x => new
            {
                type = "achievements",
                id = x.a.Id.ToString(CultureInfo.InvariantCulture),
                attributes = new
                {
                    title = x.a.Title,
                    description = x.a.Description,
                    points = x.a.Points,
                    pointsWeighted = x.a.TrueRatio,
                    badgeUrl = Url + "/Badge/" + x.a.Id + ".png",
                    orderColumn = x.a.DisplayOrder
                },
                relationships = new { achievementSet = new { data = new { type = "achievement-sets", id = x.set.Id.ToString(CultureInfo.InvariantCulture) } } }
            });
        }

        private object PlayerAchievements(Func<string, string> q)
        {
            int setId = int.Parse(q("filter[achievementSetId]"));
            FakeSet set = Games.Values.SelectMany(x => x.Sets).First(x => x.Id == setId);

            return Page(set.Achievements.Where(a => a.Softcore.HasValue).ToList(), q, a => new
            {
                type = "player-achievements",
                id = UserName + "-" + a.Id,
                attributes = new
                {
                    unlockedAt = V2Date(a.Softcore.Value),
                    unlockedHardcoreAt = a.Hardcore.HasValue ? V2Date(a.Hardcore.Value) : null
                },
                relationships = new { achievement = new { data = new { type = "achievements", id = a.Id.ToString(CultureInfo.InvariantCulture) } } }
            });
        }

        private static object Page<T>(List<T> items, Func<string, string> q, Func<T, object> resource)
        {
            int size = int.Parse(q("page[size]") ?? "100");
            int number = int.Parse(q("page[number]") ?? "1");
            int lastPage = Math.Max(1, (items.Count + size - 1) / size);

            return new
            {
                data = items.Skip((number - 1) * size).Take(size).Select(resource).ToArray(),
                meta = new { page = new { currentPage = number, lastPage, perPage = size, total = items.Count } }
            };
        }

        // ---- Encoding --------------------------------------------------------------------------------------------

        // v1 dates: UTC, "yyyy-MM-dd HH:mm:ss". v2: ISO 8601 with Z.
        public static string V1Date(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        public static string V2Date(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ss.000000Z", CultureInfo.InvariantCulture);
        public static DateTime Truncate(DateTime utc) => new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

        private static ResponseMessage Json(object body, string contentType = "application/json")
        {
            return Text(200, JsonConvert.SerializeObject(body), contentType);
        }

        private static ResponseMessage Text(int status, string body, string contentType)
        {
            ResponseMessage response = new ResponseMessage
            {
                StatusCode = status,
                BodyData = new BodyData { BodyAsString = body, DetectedBodyType = BodyType.String, Encoding = Encoding.UTF8 }
            };
            response.AddHeader("Content-Type", contentType);
            return response;
        }

        // A 1x1 transparent PNG, for badges and pictures.
        private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    }
}
