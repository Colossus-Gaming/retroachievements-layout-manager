using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // Achievements and games as the tracker hands them to MainWindow. Badges point at a FakeRa, which serves any
    // .png, so the pages load real images without leaving the machine.
    internal static class OverlayData
    {
        public static Achievement Achievement(string badgeBase, int id, DateTime? earnedUtc = null, int points = 5, int trueRatio = 10, int displayOrder = 0)
        {
            return new Achievement
            {
                Id = id,
                GameId = 228,
                GameTitle = "Super Mario World",
                Title = "Achievement " + id,
                Description = "Description of " + id,
                Points = points,
                TrueRatio = trueRatio,
                BadgeUri = badgeBase + "/Badge/" + id + ".png",
                DisplayOrder = displayOrder == 0 ? id : displayOrder,
                // RA's dates arrive as UTC with Kind Unspecified.
                DateEarned = earnedUtc.HasValue ? DateTime.SpecifyKind(earnedUtc.Value, DateTimeKind.Unspecified) : (DateTime?)null
            };
        }

        public static GameInfo Game(string badgeBase, string title, IEnumerable<Achievement> achievements)
        {
            return new GameInfo
            {
                Id = 228,
                Title = title,
                ConsoleId = 3,
                BadgeUri = badgeBase + "/Images/228-icon.png",
                ImageTitle = badgeBase + "/Images/228-title.png",
                ImageIngame = badgeBase + "/Images/228-ingame.png",
                ImageBoxArt = badgeBase + "/Images/228-box.png",
                Developer = "Nintendo EAD",
                Publisher = "Nintendo",
                Genre = "Platformer",
                Released = "1990-11-21",
                Achievements = achievements.ToList()
            };
        }
    }

    // The calls MainWindow makes to push a poll's results to the overlay controllers, copied from
    // Forms/MainWindow.cs (UpdateUserInfo, UpdateGameInfo) so the overlays get exactly what the app sends.
    internal static class MainWindowPush
    {
        public static void UserInfo(UserSummary user)
        {
            UserInfoController.Instance.SetRank(user.Rank == 0 ? "No Rank" : user.Rank.ToString());
            UserInfoController.Instance.SetPoints(user.TotalPoints.ToString());
            UserInfoController.Instance.SetTruePoints(user.TotalTruePoints.ToString());
            UserInfoController.Instance.SetRatio(user.RetroRatio);
        }

        public static void GameInfo(GameInfo game)
        {
            GameInfoController.Instance.SetTitleValue(game.Title);
            GameInfoController.Instance.SetDeveloperValue(game.Developer);
            GameInfoController.Instance.SetPublisherValue(game.Publisher);
            GameInfoController.Instance.SetGenreValue(game.Genre);
            GameInfoController.Instance.SetConsoleValue(game.ConsoleName);
            GameInfoController.Instance.SetReleaseDateValue(game.Released);
        }

        public static void GameProgress(GameInfo game)
        {
            GameProgressController.Instance.SetGameAchievements(game.AchievementsEarned.ToString(), game.Achievements == null ? "0" : game.Achievements.Count.ToString());
            GameProgressController.Instance.SetGamePoints(game.GamePointsEarned.ToString(), game.GamePointsPossible.ToString());
            GameProgressController.Instance.SetGameTruePoints(game.GameTruePointsEarned.ToString(), game.GameTruePointsPossible.ToString());
            GameProgressController.Instance.SetCompleted(game.Achievements == null ? 0.00f : game.AchievementsEarned / (float)game.Achievements.Count * 100f);
            GameProgressController.Instance.SetGameRatio();
        }

        // MainWindow.SetFocus: the viewed achievement, or the game summary once every achievement is unlocked.
        public static void Mastery(GameInfo game)
        {
            FocusController.Instance.SetFocus((Achievement)null);
            FocusController.Instance.SetFocus(game);
        }
    }
}
