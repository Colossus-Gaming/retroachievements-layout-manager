namespace Retro_Achievement_Tracker.Models
{
    public class Constants
    {
        // The end-to-end tests run the app against a mock server: when RAT_TEST_SERVER is set, every RA, media and
        // update request goes there instead. Only a server on this machine: a stray value must not send the API key
        // or the update check anywhere else.
        private static readonly string TEST_SERVER = LoopbackOnly(System.Environment.GetEnvironmentVariable("RAT_TEST_SERVER"));

        private static string LoopbackOnly(string url)
        {
            return System.Uri.TryCreate(url, System.UriKind.Absolute, out System.Uri uri) && uri.IsLoopback ? url : null;
        }

        public static readonly string GITHUB_AUTO_UPDATE_URL = TEST_SERVER != null ? TEST_SERVER + "/update.xml" : "https://github.com/Colossus-Gaming/retroachievements-layout-manager/releases/download/release-management/ra-layout-manager-release.xml";
        public static readonly string RETRO_ACHIEVEMENTS_URL = TEST_SERVER ?? "https://retroachievements.org";
        public static readonly string RETRO_ACHIEVEMENTS_V2_URL = (TEST_SERVER ?? "https://api.retroachievements.org") + "/v2/";
        public static readonly string RETRO_ACHIEVEMENTS_MEDIA_URL = TEST_SERVER ?? "http://media.retroachievements.org";
        public static readonly string RETRO_ACHIEVEMENTS_PROFILE_PIC_URL = RETRO_ACHIEVEMENTS_URL + "/UserPic/{0}.png";
        // Seconds between polls; the end-to-end tests shorten it with RAT_POLL_SECONDS.
        public static readonly int POLL_SECONDS = int.TryParse(System.Environment.GetEnvironmentVariable("RAT_POLL_SECONDS"), out int seconds) && seconds > 0 ? seconds : 30;

        public static readonly string RETRO_ACHIEVEMENTS_API_GET_USER = "/API/API_GetUserSummary.php?z={0}&y={1}&u={2}&g=1&a=1";
        public static readonly string RETRO_ACHIEVEMENTS_API_GET_RECENTLY_PLAYED = "/API/API_GetUserRecentlyPlayedGames.php?z={0}&y={1}&u={2}&c=1";
        public static readonly string RETRO_ACHIEVEMENTS_API_GET_RECENT_ACHIEVEMENTS = "/API/API_GetUserRecentAchievements.php?z={0}&y={1}&u={2}&m={3}";
        public static readonly string RETRO_ACHIEVEMENTS_API_GET_GAME = "/API/API_GetGameInfoAndUserProgress.php?z={0}&y={1}&u={2}&g={3}";
        public static readonly string RETRO_ACHIEVEMENTS_API_GET_GAME_EXTENDED = "/API/API_GetGameExtended.php?&u={0}&y={1}&i={2}";

        public static readonly string RETRO_ACHIEVEMENTS_RSS_NEWS_URI = "/rss-news";
        public static readonly string RETRO_ACHIEVEMENTS_RSS_CHEEVO_URI = "/rss-newachievements";
        public static readonly string RETRO_ACHIEVEMENTS_RSS_FORUM_URI = "/rss-forum";
        public static readonly string RETRO_ACHIEVEMENTS_RSS_FRIEND_URI = "/rss-activity?u={0}";

        public static readonly string RETRO_ACHIEVEMENTS_LABEL_MSG_CHEEVO_POP = "CHEEVOS POP!";
        public static readonly string RETRO_ACHIEVEMENTS_LABEL_MSG_CHANGING_TITLE = "Changing game to [{0}]";
        public static readonly string RETRO_ACHIEVEMENTS_LABEL_MSG_COUNTDOWN = "Updating in {0}...";
        public static readonly string RETRO_ACHIEVEMENTS_LABEL_MSG_UPDATING_USER_INFO = "Updating user info";
        public static readonly string RETRO_ACHIEVEMENTS_LABEL_MSG_UPDATING_GAME_INFO = "Updating game info";
        public static readonly string RETRO_ACHIEVEMENTS_LABEL_MSG_UPDATING_RSS_FEED = "Updating game info";

        public static readonly string RETRO_ACHIEVEMENTS_RSS_NEWS_HTML = "<!DOCTYPE html><html><style> html {{ color: #ffffff; font-family: \"Lucida Console Bold\", \"Courier New\", monospace; font-size: 14px; background-color: #272727; }} a:link {{ color: #ffa200; }} </style><body>{0}</body></html>";
        private Constants() { }
    }
}
