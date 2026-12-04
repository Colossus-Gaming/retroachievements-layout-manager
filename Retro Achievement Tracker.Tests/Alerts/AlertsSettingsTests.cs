using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Properties;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;

namespace Retro_Achievement_Tracker.Tests.Alerts
{
    // Every Alerts setting: the setter stores the value under its own key and the getter gives it back. The alerts
    // window is closed, so the setters only store (SetAllSettings does nothing while it is closed).
    [TestFixture]
    public class AlertsSettingsTests
    {
        // The singleton makes its window when first touched: on the UI thread, like the app.
        private static AlertsController Alerts => UiThread.Invoke(() => AlertsController.Instance);

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Assert.That(Alerts.IsOpen, Is.False, "an earlier test left the alerts window open");
        }

        [TearDown]
        public void TearDown() => TestEnvironment.ResetSettings();

        // property, settings key, a value that isn't the default.
        private static readonly object[][] Mappings =
        {
            new object[] { "AchievementAlertEnable", "alerts_achievement_enable", false },
            new object[] { "MasteryAlertEnable", "alerts_mastery_enable", false },
            new object[] { "AdvancedSettingsEnabled", "alerts_advanced_options_enabled", true },
            new object[] { "SimpleFontColor", "notification_font_color_hex_code", "#010203" },
            new object[] { "SimpleFontOutlineColor", "notification_font_outline_color_hex", "#040506" },
            new object[] { "SimpleFontOutlineSize", "notification_font_outline_size", 7 },
            new object[] { "SimpleFontOutlineEnabled", "notification_font_outline_enabled", false },
            new object[] { "TitleColor", "alerts_title_color", "#111111" },
            new object[] { "DescriptionColor", "alerts_description_color", "#222222" },
            new object[] { "PointsColor", "alerts_points_color", "#333333" },
            new object[] { "LineColor", "alerts_line_color", "#444444" },
            new object[] { "TitleOutlineEnabled", "alerts_title_outline_enabled", true },
            new object[] { "DescriptionOutlineEnabled", "alerts_description_outline_enabled", true },
            new object[] { "PointsOutlineEnabled", "alerts_points_outline_enabled", true },
            new object[] { "LineOutlineEnabled", "alerts_line_outline_enabled", true },
            new object[] { "TitleOutlineColor", "alerts_title_outline_color", "#555555" },
            new object[] { "DescriptionOutlineColor", "alerts_description_outline_color", "#666666" },
            new object[] { "PointsOutlineColor", "alerts_points_outline_color", "#777777" },
            new object[] { "LineOutlineColor", "alerts_line_outline_color", "#888888" },
            new object[] { "TitleOutlineSize", "alerts_title_outline_size", 3 },
            new object[] { "DescriptionOutlineSize", "alerts_description_outline_size", 4 },
            new object[] { "PointsOutlineSize", "alerts_points_outline_size", 5 },
            new object[] { "LineOutlineSize", "alerts_line_outline_size", 6 },
            new object[] { "BorderEnabled", "notifications_border_enable", false },
            new object[] { "BorderBackgroundColor", "notifications_background_color", "#999999" },
            new object[] { "WindowBackgroundColor", "alerts_window_background_color", "#00FF00" },
            new object[] { "WindowTransparent", "alerts_window_background_transparent", true },
            new object[] { "CustomAchievementEnabled", "notification_custom_achievement_enable", true },
            new object[] { "CustomMasteryEnabled", "notification_custom_mastery_enable", true },
            new object[] { "CustomAchievementX", "notification_custom_achievement_x", 11 },
            new object[] { "CustomAchievementY", "notification_custom_achievement_y", 12 },
            new object[] { "CustomMasteryX", "notification_custom_mastery_x", 13 },
            new object[] { "CustomMasteryY", "notification_custom_mastery_y", 14 },
            new object[] { "CustomAchievementScale", "notification_custom_achievement_scale", 1.25m },
            new object[] { "CustomMasteryScale", "notification_custom_mastery_scale", 0.75m },
            new object[] { "CustomAchievementInTime", "notification_custom_achievement_fade_in", 101 },
            new object[] { "CustomAchievementOutTime", "notification_custom_achievement_fade_out", 102 },
            new object[] { "CustomMasteryInTime", "notification_custom_mastery_fade_in", 103 },
            new object[] { "CustomMasteryOutTime", "notification_custom_mastery_fade_out", 104 },
            new object[] { "CustomAchievementInSpeed", "alerts_custom_achievement_in_speed", 105 },
            new object[] { "CustomAchievementOutSpeed", "alerts_custom_achievement_out_speed", 106 },
            new object[] { "CustomMasteryInSpeed", "alerts_custom_mastery_in_speed", 107 },
            new object[] { "CustomMasteryOutSpeed", "alerts_custom_mastery_out_speed", 108 },
            new object[] { "CustomAchievementFile", "notification_custom_achievement_file", @"C:\nowhere\core.webm" },
            new object[] { "CustomMasteryFile", "notification_custom_mastery_file", @"C:\nowhere\mastery.webm" },
            new object[] { "AutoLaunch", "auto_notifications", true },
            new object[] { "SubsetAlertEnabled", "alerts_subset_enable", true },
            new object[] { "SubsetTitleColor", "alerts_subset_title_color", "#123456" },
            new object[] { "CustomSubsetEnabled", "alerts_subset_custom_enable", true },
            new object[] { "CustomSubsetFile", "alerts_subset_custom_file", @"C:\nowhere\subset.webm" },
            new object[] { "CustomSubsetX", "alerts_subset_custom_x", 15 },
            new object[] { "CustomSubsetY", "alerts_subset_custom_y", 16 },
            new object[] { "CustomSubsetScale", "alerts_subset_custom_scale", 2.5m },
            new object[] { "CustomSubsetInTime", "alerts_subset_custom_in_time", 109 },
            new object[] { "CustomSubsetOutTime", "alerts_subset_custom_out_time", 110 },
            new object[] { "CustomSubsetInSpeed", "alerts_subset_custom_in_speed", 111 },
            new object[] { "CustomSubsetOutSpeed", "alerts_subset_custom_out_speed", 112 },
        };

        private static readonly string[] FontProperties = { "SimpleFontFamily", "TitleFontFamily", "DescriptionFontFamily", "PointsFontFamily" };
        private static readonly string[] FontSettings = { "notification_font_family_name", "alerts_title_font_family", "alerts_description_font_family", "alerts_points_font_family" };

        private static readonly string[] DirectionProperties = { "AchievementAnimationIn", "AchievementAnimationOut", "MasteryAnimationIn", "MasteryAnimationOut", "SubsetAnimationIn", "SubsetAnimationOut" };
        private static readonly string[] DirectionSettings = { "notifications_achievement_in_animation", "notifications_achievement_out_animation", "notifications_mastery_in_animation", "notifications_mastery_out_animation", "alerts_subset_in_animation", "alerts_subset_out_animation" };

        private static PropertyInfo Property(string name) => typeof(AlertsController).GetProperty(name);

        [TestCaseSource(nameof(Mappings))]
        public void Setter_StoresUnderItsKey_GetterReturnsIt(string property, string setting, object value)
        {
            Assert.That(Settings.Default[setting], Is.Not.EqualTo(value), "pick a value that isn't the default");

            Property(property).SetValue(Alerts, value);

            Assert.That(Settings.Default[setting], Is.EqualTo(value));
            Assert.That(Property(property).GetValue(Alerts), Is.EqualTo(value));
        }

        [Test]
        public void EverySettableProperty_IsCovered()
        {
            IEnumerable<string> covered = Mappings.Select(x => (string)x[0]).Concat(FontProperties).Concat(DirectionProperties);

            Assert.That(typeof(AlertsController).GetProperties().Where(x => x.CanWrite).Select(x => x.Name), Is.EquivalentTo(covered));
        }

        // ---- Fonts -----------------------------------------------------------------------------------------------

        [Test]
        public void FontFamilies_RoundTripByName([Range(0, 3)] int i)
        {
            FontFamily arial = new FontFamily("Arial");

            Property(FontProperties[i]).SetValue(Alerts, arial);

            Assert.That(Settings.Default[FontSettings[i]], Is.EqualTo("Arial"));
            Assert.That(((FontFamily)Property(FontProperties[i]).GetValue(Alerts)).Name, Is.EqualTo("Arial"));
        }

        [Test]
        public void FontFamilies_UnknownName_FallsBackToTheFirstInstalledFont([Range(0, 3)] int i)
        {
            Settings.Default[FontSettings[i]] = "No Such Font 12345";
            string first = FontFamily.Families[0].Name;

            Assert.That(((FontFamily)Property(FontProperties[i]).GetValue(Alerts)).Name, Is.EqualTo(first));
            Assert.That(Settings.Default[FontSettings[i]], Is.EqualTo(first), "the fallback is stored");
        }

        // ---- Animation directions --------------------------------------------------------------------------------

        [Test]
        public void Directions_RoundTripEveryValue([Range(0, 5)] int i, [Values] AnimationDirection direction)
        {
            Property(DirectionProperties[i]).SetValue(Alerts, direction);

            Assert.That(Settings.Default[DirectionSettings[i]], Is.EqualTo(direction.ToString()));
            Assert.That(Property(DirectionProperties[i]).GetValue(Alerts), Is.EqualTo(direction));
        }

        // Out of the box: in STATIC, out UP.
        [Test]
        public void Directions_Defaults([Range(0, 5)] int i)
        {
            Assert.That(Property(DirectionProperties[i]).GetValue(Alerts), Is.EqualTo(DirectionProperties[i].EndsWith("In") ? AnimationDirection.STATIC : AnimationDirection.UP));
        }

        [Test]
        public void CoreAndMasteryDirections_BadValue_IsStatic([Range(0, 3)] int i, [Values("bogus", "up", "", "3")] string stored)
        {
            Settings.Default[DirectionSettings[i]] = stored;

            Assert.That(Property(DirectionProperties[i]).GetValue(Alerts), Is.EqualTo(AnimationDirection.STATIC));
        }

        [Test]
        public void SubsetDirections_BadValue_IsTheDefault([Values(4, 5)] int i, [Values("bogus", "up", "", null)] string stored)
        {
            Settings.Default[DirectionSettings[i]] = stored;

            Assert.That(Property(DirectionProperties[i]).GetValue(Alerts), Is.EqualTo(i == 4 ? AnimationDirection.STATIC : AnimationDirection.UP));
        }

        [Test]
        [Ignore("App bug: SubsetAnimationIn/Out parse with Enum.TryParse, which accepts any number, so \"9\" in user.config gives an undefined AnimationDirection (the core/mastery getters give STATIC)")]
        public void SubsetDirections_Number_IsTheDefault([Values(4, 5)] int i)
        {
            Settings.Default[DirectionSettings[i]] = "9";

            Assert.That(Enum.IsDefined(typeof(AnimationDirection), Property(DirectionProperties[i]).GetValue(Alerts)), Is.True);
        }
    }
}
