using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Retro_Achievement_Tracker.Models
{
    public sealed class StreamLabelController
    {
        private static readonly StreamLabelController instance = new StreamLabelController();
        private Stopwatch StreamLabelsStopwatch;
        private Task StreamLabelsTask;
        private readonly ConcurrentQueue<Tuple<Task, bool>> StreamLabelsRequests;
        private StreamLabelController()
        {
            StreamLabelsRequests = new ConcurrentQueue<Tuple<Task, bool>>();
            StreamLabelsStopwatch = new Stopwatch();
            StreamLabelsTask = Task.Factory.StartNew(() => { });
        }
        public static StreamLabelController Instance
        {
            get
            {
                return instance;
            }
        }
        private Tuple<Task, bool> StreamLabelDequeue()
        {
            StreamLabelsRequests.TryDequeue(out Tuple<Task, bool> task);

            return task;
        }
        public void RunNotifications()
        {
            if (StreamLabelsRequests.Count > 0 && !StreamLabelsStopwatch.IsRunning)
            {
                StreamLabelsTask = Task.Factory.StartNew(RunStreamLabelsTask, System.Threading.CancellationToken.None);
            }
        }
        private async void RunStreamLabelsTask()
        {
            StreamLabelsStopwatch = Stopwatch.StartNew();

            while (StreamLabelsStopwatch.IsRunning)
            {
                Tuple<Task, bool> notificationRequest = StreamLabelDequeue();

                notificationRequest.Item1.Start();

                if (notificationRequest.Item2)
                {
                    await Task.Delay(1000);
                }

                if (StreamLabelsRequests.Count == 0)
                {
                    StreamLabelsStopwatch.Stop();
                }
            }
        }
        public void EnqueueFocus(Achievement currentlyViewingAchievement)
        {
            WriteFocusStreamLabels(currentlyViewingAchievement);
        }
        public void ClearFocus()
        {
            ClearFocusStreamLabels();
        }
        public void EnqueueAlert(Achievement currentlyViewingAchievement)
        {
            WriteAlertsStreamLabels(currentlyViewingAchievement);
        }
        public void EnqueueAlert(GameInfo gameInfo)
        {
            WriteAlertsStreamLabels(gameInfo);
        }
        public void EnqueueUserInfo(UserSummary userSummary)
        {
            WriteUserInfoStreamLabels(userSummary);
        }
        public void EnqueueGameInfo(GameInfo gameInfo)
        {
            WriteGameInfoStreamLabels(gameInfo);
        }
        public void EnqueueGameProgress(GameInfo gameInfo)
        {
            WriteGameProgressStreamLabels(gameInfo);
        }
        public void EnqueueRecentUnlocks(List<Achievement> achievements)
        {
            WriteLastFiveStreamLabels(achievements);
        }
        // Every label write goes through here: a locked or missing file loses that label, not the alert, poll or set
        // change that wrote it. Rich Presence writes its own label, as it retries a failed write.
        internal static void Write(string path, string text)
        {
            try
            {
                File.WriteAllText(Directory.GetCurrentDirectory() + path, text);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // Not cleared by ClearAllStreamLabels: that runs on every game change, after the poll may already have written the new text.
        public void EnqueueRichPresence(string message)
        {
            File.WriteAllText(@Directory.GetCurrentDirectory() + "/stream-labels/rich-presence.txt", message);
        }
        private void WriteFocusStreamLabels(Achievement currentlyViewingAchievement)
        {
            if (currentlyViewingAchievement != null)
            {
                Write("/stream-labels/focus/title.txt", currentlyViewingAchievement.Title);
                Write("/stream-labels/focus/description.txt", currentlyViewingAchievement.Description);
                Write("/stream-labels/focus/points.txt", currentlyViewingAchievement.Points.ToString());

                Write("/stream-labels/focus/data.json", JsonConvert.SerializeObject(currentlyViewingAchievement));
            }
            else
            {
                ClearFocusStreamLabels();
            }
        }

        private void ClearFocusStreamLabels()
        {
            Write("/stream-labels/focus/title.txt", string.Empty);
            Write("/stream-labels/focus/description.txt", string.Empty);
            Write("/stream-labels/focus/points.txt", string.Empty);
            Write("/stream-labels/focus/data.json", "{}");
        }

        // Five slots, newest first. Slots past the list are emptied: a shorter list (another set, fewer unlocks)
        // must not leave the previous list's achievements behind.
        private void WriteLastFiveStreamLabels(List<Achievement> achievements)
        {
            achievements = achievements ?? new List<Achievement>();
            achievements.Sort();
            achievements.Reverse();

            for (int i = 0; i < 5; i++)
            {
                if (i < achievements.Count && achievements[i].DateEarned.HasValue)
                {
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-title.txt", achievements[i].Title);
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-description.txt", achievements[i].Description);
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-points.txt", achievements[i].Points.ToString());
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-data.json", JsonConvert.SerializeObject(achievements[i]));
                }
                else
                {
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-title.txt", string.Empty);
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-description.txt", string.Empty);
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-points.txt", string.Empty);
                    Write("/stream-labels/last-five/last-" + (i + 1) + "-data.json", "{}");
                }
            }
        }

        private void WriteUserInfoStreamLabels(UserSummary userSummary)
        {
            if (userSummary != null)
            {
                Write("/stream-labels/user-info/rank.txt", userSummary.Rank == 0 ? "No Rank" : userSummary.Rank.ToString());
                Write("/stream-labels/user-info/ratio.txt", userSummary.RetroRatio);
                Write("/stream-labels/user-info/points.txt", userSummary.TotalPoints.ToString());
                Write("/stream-labels/user-info/true-points.txt", userSummary.TotalTruePoints.ToString());
                Write("/stream-labels/user-info/data.json", JsonConvert.SerializeObject(userSummary));
            }
        }
        private void WriteGameInfoStreamLabels(GameInfo gameInfo)
        {
            if (gameInfo != null)
            {
                Write("/stream-labels/game-info/title.txt", gameInfo.Title);
                Write("/stream-labels/game-info/console.txt", gameInfo.ConsoleName);
                Write("/stream-labels/game-info/developer.txt", gameInfo.Developer);
                Write("/stream-labels/game-info/publisher.txt", gameInfo.Publisher);
                Write("/stream-labels/game-info/genre.txt", gameInfo.Genre);
                Write("/stream-labels/game-info/released.txt", gameInfo.Released);

                Write("/stream-labels/game-info/data.json", JsonConvert.SerializeObject(gameInfo));
            }
        }
        private void WriteGameProgressStreamLabels(GameInfo gameInfo)
        {
            if (gameInfo != null)
            {
                Write("/stream-labels/game-info/ratio.txt", gameInfo.GameTruePointsPossible == 0 ? "0" : (Convert.ToDecimal(gameInfo.GameTruePointsPossible) / Convert.ToDecimal(gameInfo.GamePointsPossible)).ToString("0.00"));
                Write("/stream-labels/game-info/points.txt", gameInfo.GamePointsPossible == 0 ? "0 / 0" : gameInfo.GamePointsEarned.ToString() + " / " + gameInfo.GamePointsPossible.ToString());
                Write("/stream-labels/game-info/true-points.txt", gameInfo.GameTruePointsPossible == 0 ? "0 / 0" : gameInfo.GameTruePointsEarned.ToString() + " / " + gameInfo.GameTruePointsPossible.ToString());
                Write("/stream-labels/game-info/achievements.txt", gameInfo.AchievementsEarned + " / " + (gameInfo.Achievements == null ? 0 : gameInfo.Achievements.Count));
                Write("/stream-labels/game-info/completed.txt", (gameInfo.Achievements == null || gameInfo.Achievements.Count == 0 ? 0 :
                    (Convert.ToDecimal(gameInfo.Achievements.Count(achievement => achievement.DateEarned.HasValue), CultureInfo.CurrentCulture) / Convert.ToDecimal(gameInfo.Achievements == null ? 0 :
                    gameInfo.Achievements.Count, CultureInfo.CurrentCulture) * 100)).ToString("0.00") + " %");
            }
        }
        private void WriteAlertsStreamLabels(Achievement achievement)
        {
            if (achievement != null)
            {
                Write("/stream-labels/alerts/title.txt", achievement.Title);
                Write("/stream-labels/alerts/description.txt", achievement.Description);
                Write("/stream-labels/alerts/points.txt", achievement.Points.ToString());

                Write("/stream-labels/alerts/data.json", JsonConvert.SerializeObject(achievement));
            }
            else
            {
                Write("/stream-labels/alerts/data.json", "{}");
            }
        }
        private void WriteAlertsStreamLabels(GameInfo gameInfo)
        {
            if (gameInfo != null)
            {
                Write("/stream-labels/alerts/data.json", JsonConvert.SerializeObject(gameInfo));
            }
            else
            {
                Write("/stream-labels/alerts/data.json", "{}");
            }
        }
        public void ClearAllStreamLabels()
        {
            Write("/stream-labels/focus/title.txt", string.Empty);
            Write("/stream-labels/focus/description.txt", string.Empty);
            Write("/stream-labels/focus/points.txt", string.Empty);

            Write("/stream-labels/focus/data.json", "{}");

            Write("/stream-labels/alerts/data.json", "{}");

            Write("/stream-labels/game-info/title.txt", string.Empty);
            Write("/stream-labels/game-info/console.txt", string.Empty);
            Write("/stream-labels/game-info/developer.txt", string.Empty);
            Write("/stream-labels/game-info/publisher.txt", string.Empty);
            Write("/stream-labels/game-info/genre.txt", string.Empty);
            Write("/stream-labels/game-info/released.txt", string.Empty);

            Write("/stream-labels/game-info/ratio.txt", string.Empty);
            Write("/stream-labels/game-info/points.txt", string.Empty);
            Write("/stream-labels/game-info/true-points.txt", string.Empty);
            Write("/stream-labels/game-info/achievements.txt", string.Empty);
            Write("/stream-labels/game-info/completed.txt", string.Empty);

            Write("/stream-labels/game-info/data.json", "{}");

            Write("/stream-labels/user-info/rank.txt", string.Empty);
            Write("/stream-labels/user-info/awards.txt", string.Empty);
            Write("/stream-labels/user-info/ratio.txt", string.Empty);
            Write("/stream-labels/user-info/points.txt", string.Empty);
            Write("/stream-labels/user-info/true-points.txt", string.Empty);

            Write("/stream-labels/user-info/data.json", "{}");

            for (int i = 0; i < 5; i++)
            {
                Write("/stream-labels/last-five/last-" + (i + 1) + "-title.txt", string.Empty);
                Write("/stream-labels/last-five/last-" + (i + 1) + "-description.txt", string.Empty);
                Write("/stream-labels/last-five/last-" + (i + 1) + "-points.txt", string.Empty);

                Write("/stream-labels/last-five/last-" + (i + 1) + "-data.json", "{}");
            }
        }
    }
}
