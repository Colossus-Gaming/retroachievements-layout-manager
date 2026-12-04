using NUnit.Framework;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Tests.Support;
using System.IO;
using System.Reflection;

namespace Retro_Achievement_Tracker.Tests.Alerts
{
    // Which video, timing and animation an alert gets: the default, the core custom video, or the subset custom
    // video (issue #43). The choice lives in private members; the page tests check that it reaches the page.
    [TestFixture]
    public class AlertStyleSelectionTests
    {
        private static AlertsController Alerts => UiThread.Invoke(() => AlertsController.Instance);

        private string coreFile;
        private string subsetFile;
        private string masteryFile;

        [SetUp]
        public void SetUp()
        {
            TestEnvironment.ResetSettings();
            Assert.That(Alerts.IsOpen, Is.False, "an earlier test left the alerts window open");

            string folder = Path.Combine(TestEnvironment.WorkDir, "style-videos");
            Directory.CreateDirectory(folder);
            coreFile = Write(folder, "core.webm");
            subsetFile = Write(folder, "subset.webm");
            masteryFile = Write(folder, "mastery.webm");
        }

        [TearDown]
        public void TearDown()
        {
            TestEnvironment.ResetSettings();
            Apply(false);
        }

        private static string Write(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, "only its existence matters here");
            return path;
        }

        private struct Style
        {
            public bool Custom;
            public int InTime, OutTime, InSpeed, OutSpeed;
            public AnimationDirection In, Out;

            public override string ToString() => $"custom={Custom} in={InTime}/{InSpeed}/{In} out={OutTime}/{OutSpeed}/{Out}";
        }

        private static T Private<T>(string name)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            AlertsController alerts = Alerts;
            PropertyInfo property = typeof(AlertsController).GetProperty(name, flags);
            return (T)(property != null ? property.GetValue(alerts) : typeof(AlertsController).GetField(name, flags).GetValue(alerts));
        }

        // What CheckForNotifications does before an alert plays: style the achievement element for core or subset.
        // The window isn't open, so the page calls go nowhere.
        private static void Apply(bool subset)
        {
            MethodInfo apply = typeof(AlertsController).GetMethod("SetAchievementSettings", BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(bool) }, null);
            UiThread.Invoke(() => apply.Invoke(AlertsController.Instance, new object[] { subset }));
        }

        private static Style Achievement(bool subset)
        {
            Apply(subset);
            Assert.That(Private<bool>("AppliedSubsetStyle"), Is.EqualTo(subset));

            return new Style
            {
                Custom = Private<bool>("UseCustomAchievementVideo"),
                InTime = Private<int>("AchievementInTime"),
                OutTime = Private<int>("AchievementOutTime"),
                InSpeed = Private<int>("AchievementInSpeed"),
                OutSpeed = Private<int>("AchievementOutSpeed"),
                In = Private<AnimationDirection>("AchievementInDirection"),
                Out = Private<AnimationDirection>("AchievementOutDirection")
            };
        }

        private static Style Mastery() => new Style
        {
            Custom = Private<bool>("UseCustomMastery"),
            InTime = Private<int>("MasteryInTime"),
            OutTime = Private<int>("MasteryOutTime"),
            InSpeed = Private<int>("MasteryInSpeed"),
            OutSpeed = Private<int>("MasteryOutSpeed"),
            In = Private<AnimationDirection>("MasteryInDirection"),
            Out = Private<AnimationDirection>("MasteryOutDirection")
        };

        // The default video: in at once, out (up, 0.7 s) at 5.2 s.
        private static readonly Style Default = new Style { Custom = false, InTime = 0, OutTime = 5200, InSpeed = 0, OutSpeed = 700, In = AnimationDirection.STATIC, Out = AnimationDirection.UP };

        private static readonly Style CoreCustom = new Style { Custom = true, InTime = 120, OutTime = 340, InSpeed = 56, OutSpeed = 78, In = AnimationDirection.LEFT, Out = AnimationDirection.RIGHT };

        private static readonly Style SubsetCustom = new Style { Custom = true, InTime = 210, OutTime = 430, InSpeed = 65, OutSpeed = 87, In = AnimationDirection.DOWN, Out = AnimationDirection.LEFT };

        private void UseCoreCustom()
        {
            AlertsController alerts = Alerts;
            alerts.CustomAchievementFile = coreFile;
            alerts.CustomAchievementEnabled = true;
            alerts.CustomAchievementInTime = CoreCustom.InTime;
            alerts.CustomAchievementOutTime = CoreCustom.OutTime;
            alerts.CustomAchievementInSpeed = CoreCustom.InSpeed;
            alerts.CustomAchievementOutSpeed = CoreCustom.OutSpeed;
            alerts.AchievementAnimationIn = CoreCustom.In;
            alerts.AchievementAnimationOut = CoreCustom.Out;
        }

        private void UseSubsetCustom()
        {
            AlertsController alerts = Alerts;
            alerts.SubsetAlertEnabled = true;
            alerts.CustomSubsetFile = subsetFile;
            alerts.CustomSubsetEnabled = true;
            alerts.CustomSubsetInTime = SubsetCustom.InTime;
            alerts.CustomSubsetOutTime = SubsetCustom.OutTime;
            alerts.CustomSubsetInSpeed = SubsetCustom.InSpeed;
            alerts.CustomSubsetOutSpeed = SubsetCustom.OutSpeed;
            alerts.SubsetAnimationIn = SubsetCustom.In;
            alerts.SubsetAnimationOut = SubsetCustom.Out;
        }

        [Test]
        public void NoCustomVideo_CoreAndSubsetBothUseTheDefault()
        {
            Alerts.SubsetAlertEnabled = true;

            Assert.That(Achievement(false), Is.EqualTo(Default));
            Assert.That(Achievement(true), Is.EqualTo(Default));
        }

        [Test]
        public void CoreCustom_CoreAlertUsesItsTimingAndDirections()
        {
            UseCoreCustom();

            Assert.That(Achievement(false), Is.EqualTo(CoreCustom));
        }

        // "With no custom video, subset alerts use the default video with the coloured title."
        [Test]
        public void CoreCustom_SubsetAlertWithoutItsOwnVideo_UsesTheDefault()
        {
            UseCoreCustom();
            Alerts.SubsetAlertEnabled = true;

            Assert.That(Achievement(true), Is.EqualTo(Default));
        }

        [Test]
        public void SubsetCustom_SubsetAlertUsesItsTimingAndDirections()
        {
            UseCoreCustom();
            UseSubsetCustom();

            Assert.That(Achievement(true), Is.EqualTo(SubsetCustom));
        }

        [Test]
        public void SubsetCustom_CoreAlertGoesBackToTheCoreStyle()
        {
            UseSubsetCustom();
            Assert.That(Achievement(true), Is.EqualTo(SubsetCustom));

            Assert.That(Achievement(false), Is.EqualTo(Default), "no core custom video");

            UseCoreCustom();
            Assert.That(Achievement(false), Is.EqualTo(CoreCustom));
        }

        [Test]
        public void SetAchievementSettings_ReappliesTheStyleInUse()
        {
            UseSubsetCustom();
            Apply(true);

            UiThread.Invoke(() => AlertsController.Instance.SetAchievementSettings());

            Assert.That(Private<bool>("AppliedSubsetStyle"), Is.True);
        }

        [Test]
        public void CustomEnabledButFileGone_FallsBackToTheDefault()
        {
            UseCoreCustom();
            UseSubsetCustom();
            File.Delete(coreFile);
            File.Delete(subsetFile);

            Assert.That(Achievement(false), Is.EqualTo(Default));
            Assert.That(Achievement(true), Is.EqualTo(Default));
        }

        [Test]
        public void Mastery_DefaultOrCustom()
        {
            Assert.That(Mastery(), Is.EqualTo(Default));

            AlertsController alerts = Alerts;
            alerts.CustomMasteryFile = masteryFile;
            alerts.CustomMasteryEnabled = true;
            alerts.CustomMasteryInTime = 11;
            alerts.CustomMasteryOutTime = 22;
            alerts.CustomMasteryInSpeed = 33;
            alerts.CustomMasteryOutSpeed = 44;
            alerts.MasteryAnimationIn = AnimationDirection.RIGHT;
            alerts.MasteryAnimationOut = AnimationDirection.DOWN;

            Assert.That(Mastery(), Is.EqualTo(new Style { Custom = true, InTime = 11, OutTime = 22, InSpeed = 33, OutSpeed = 44, In = AnimationDirection.RIGHT, Out = AnimationDirection.DOWN }));

            File.Delete(masteryFile);
            Assert.That(Mastery(), Is.EqualTo(Default));
        }
    }
}
