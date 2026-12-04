using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Properties;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Controllers
{
    public sealed class AlertsController
    {
        private static readonly AlertsController instance = new AlertsController();
        private static AlertsWindow AlertsWindow;
        public bool IsOpen;
        private Stopwatch NotificationsStopwatch;
        private Timer NotificationTimer;
        private ConcurrentQueue<NotificationRequest> NotificationRequests;
        private bool IsPlaying;
        private bool AnimationInPlayed;
        private bool AnimationOutPlayed;
        private bool PlayingAchievement;
        private bool IsEditingAchievement;

        public float AchievementPlayingTime;
        public float MasteryPlayingTime;

        private AlertsController()
        {
            AlertsWindow = new AlertsWindow();

            if (CustomAchievementEnabled && !File.Exists(CustomAchievementFile))
            {
                CustomAchievementEnabled = false;
            }

            if (CustomMasteryEnabled && !File.Exists(CustomMasteryFile))
            {
                CustomMasteryEnabled = false;
            }

            if (CustomSubsetEnabled && !File.Exists(CustomSubsetFile))
            {
                CustomSubsetEnabled = false;
            }

            NotificationRequests = new ConcurrentQueue<NotificationRequest>();

            NotificationsStopwatch = new Stopwatch();
        }
        public static AlertsController Instance
        {
            get
            {
                return instance;
            }
        }
        public void Close()
        {
            AlertsWindow.Close();
        }
        public void Show()
        {
            if (!IsOpen)
            {
                if (AlertsWindow == null || AlertsWindow.IsDisposed)
                {
                    AlertsWindow = new AlertsWindow();
                }

                IsPlaying = false;

                AnimationInPlayed = false;
                AnimationOutPlayed = false;

                PlayingAchievement = false;
                IsEditingAchievement = false;

                if (CustomAchievementEnabled && !File.Exists(CustomAchievementFile))
                {
                    CustomAchievementEnabled = false;
                }

                if (CustomMasteryEnabled && !File.Exists(CustomMasteryFile))
                {
                    CustomMasteryEnabled = false;
                }

                // The page can only play a custom file whose folder was mapped when it opened.
                if (CustomSubsetEnabled && !File.Exists(CustomSubsetFile))
                {
                    CustomSubsetEnabled = false;
                }

                NotificationRequests = new ConcurrentQueue<NotificationRequest>();
                NotificationsStopwatch = new Stopwatch();

                StartNewTimer();

                AlertsWindow.SetWindowBackgroundColor(WindowBackgroundColor, WindowTransparent);
                AlertsWindow.Show();
            }
            else
            {
                AlertsWindow.BringToFront();
            }
        }

        public void EnqueueAchievementNotifications(List<Achievement> achievements)
        {
            if (!AlertsWindow.IsDisposed)
            {
                if (CustomAchievementEnabled && string.IsNullOrEmpty(CustomAchievementFile))
                {
                    CustomAchievementEnabled = false;
                }

                foreach (Achievement achievement in achievements)
                {
                    NotificationRequest notificationRequest = new NotificationRequest
                    {
                        Achievement = achievement
                    };

                    NotificationRequests.Enqueue(notificationRequest);
                }
            }
        }

        public void EnqueueMasteryNotification(GameInfo gameInfoAndProgress)
        {

            NotificationRequest notificationRequest = new NotificationRequest
            {
                GameInfoAndProgress = gameInfoAndProgress
            };

            if (!AlertsWindow.IsDisposed)
            {
                if (CustomMasteryEnabled && string.IsNullOrEmpty(CustomMasteryFile))
                {
                    CustomMasteryEnabled = false;
                }

                NotificationRequests.Enqueue(notificationRequest);
            }
        }
        private NotificationRequest NotificationRequestDequeue()
        {
            NotificationRequests.TryDequeue(out NotificationRequest notificationRequest);

            return notificationRequest;
        }

        public void CheckForNotifications(object sender, EventArgs e)
        {
            // Edit mode holds the queue (leaving it restarts the timer), whatever timer is still ticking.
            if (NotificationRequests.Count > 0 && !IsPlaying && !NotificationsStopwatch.IsRunning && !IsEditingAchievement)
            {
                NotificationTimer.Stop();

                NotificationRequest notificationRequest = NotificationRequestDequeue();

                if (notificationRequest != null)
                {
                    if (notificationRequest.Achievement != null)
                    {
                        // Subset and core alerts share the achievement element, so apply the style this one needs.
                        // This also picks up a custom file moved or deleted since, and the page skips an unchanged video.
                        SetAchievementSettings(SubsetAlertEnabled && notificationRequest.Achievement.IsSubset);

                        PlayingAchievement = true;
                        AlertsWindow.StartAchievementAlert(notificationRequest.Achievement);
                    }
                    else if (notificationRequest.GameInfoAndProgress != null)
                    {
                        // The custom file may have been moved or deleted since settings were applied: re-apply so the
                        // video, position and width match the timing the alert is about to use.
                        if (UseCustomMastery != AppliedCustomMastery)
                            SetMasterySettings();

                        PlayingAchievement = false;
                        AlertsWindow.StartMasteryAlert(notificationRequest.GameInfoAndProgress);
                    }

                    RunNotificationTask();
                }
            }
        }
        private async void RunNotificationTask()
        {
            Stopwatch watch = NotificationsStopwatch = Stopwatch.StartNew();

            AnimationInPlayed = false;
            AnimationOutPlayed = false;

            AchievementPlayingTime = 0;
            MasteryPlayingTime = 0;

            int achievementInSpeed = AchievementInSpeed;
            int achievementOutSpeed = AchievementOutSpeed;

            int achievementInTime = AchievementInTime;
            int achievementOutTime = AchievementOutTime;

            int masteryInSpeed = MasteryInSpeed;
            int masteryOutSpeed = MasteryOutSpeed;

            int masteryInTime = MasteryInTime;
            int masteryOutTime = MasteryOutTime;

            // Watchdog: a video that stops reporting progress (never starts, unsupported codec, page reloaded
            // by a file change) would otherwise hold the queue forever. Healthy videos of any length keep
            // sending timeupdate, so only a stall trips it.
            float lastProgress = -1;
            long lastProgressAt = 0;

            // Closing and reopening the window starts a new queue (Show): this alert's loop ends with the old one.
            while (watch == NotificationsStopwatch && watch.IsRunning)
            {
                float progress = PlayingAchievement ? AchievementPlayingTime : MasteryPlayingTime;

                if (progress != lastProgress)
                {
                    lastProgress = progress;
                    lastProgressAt = watch.ElapsedMilliseconds;
                }
                else if (watch.ElapsedMilliseconds - lastProgressAt > 15000)
                {
                    // Never slid in: skip it. Slid in: the out-slide below takes the card off screen.
                    if (!AnimationInPlayed)
                        AnimationOutPlayed = true;

                    AnimationInPlayed = true;
                    IsPlaying = false;
                }

                if (AnimationOutPlayed && AnimationInPlayed && !IsPlaying)
                {
                    watch.Stop();

                    if (!IsEditingAchievement)
                    {
                        AlertsWindow.HideNotifications();

                        await Task.Delay(500);

                        if (watch == NotificationsStopwatch)
                            StartNewTimer();
                    }
                }

                if (PlayingAchievement)
                {
                    if (!AnimationInPlayed && AchievementPlayingTime > achievementInTime)
                    {
                        AnimationDirection inDirection = AchievementInDirection;

                        AlertsWindow.SetAchievementIn(achievementInSpeed, inDirection);
                        AnimationInPlayed = true;

                        await Task.Delay(achievementInSpeed);
                    }
                    else if (!AnimationOutPlayed && (AchievementPlayingTime > achievementOutTime || (AnimationInPlayed && !IsPlaying)))
                    {
                        AnimationDirection outDirection = AchievementOutDirection;

                        AlertsWindow.SetAchievementOut(achievementOutSpeed, outDirection);
                        AnimationOutPlayed = true;

                        await Task.Delay(achievementOutSpeed);
                    }
                }
                else
                {
                    if (!AnimationInPlayed && MasteryPlayingTime > masteryInTime)
                    {
                        AnimationDirection inDirection = MasteryInDirection;

                        AlertsWindow.SetMasteryIn(masteryInSpeed, inDirection);
                        AnimationInPlayed = true;

                        await Task.Delay(masteryInSpeed);
                    }
                    else if (!AnimationOutPlayed && (MasteryPlayingTime > masteryOutTime || (AnimationInPlayed && !IsPlaying)))
                    {
                        AnimationDirection outDirection = MasteryOutDirection;

                        AlertsWindow.SetMasteryOut(masteryOutSpeed, outDirection);
                        AnimationOutPlayed = true;

                        await Task.Delay(masteryOutSpeed);
                    }
                }
                await Task.Delay(10);
            }
        }
        private void StartNewTimer()
        {
            // Never leave an older timer ticking alongside the new one.
            NotificationTimer?.Stop();
            NotificationTimer?.Dispose();

            NotificationTimer = new Timer
            {
                Interval = 100,
                Enabled = false
            };

            NotificationTimer.Tick += new EventHandler(CheckForNotifications);

            NotificationTimer.Start();
        }

        public void SetIsPlaying(bool isPlaying) => IsPlaying = isPlaying;
        public void SetAllSettings()
        {
            if (IsOpen)
            {
                AlertsWindow.AssignJavaScriptVariables();

                AlertsWindow.SetBorderBackgroundColor(BorderBackgroundColor);
                AlertsWindow.SetWindowBackgroundColor(WindowBackgroundColor, WindowTransparent);

                if (BorderEnabled)
                {
                    AlertsWindow.EnableBorder();
                }
                else
                {
                    AlertsWindow.DisableBorder();
                }

                SetAchievementSettings();
                SetMasterySettings();

                if (AdvancedSettingsEnabled)
                {
                    SetAdvancedSettings();
                }
                else
                {
                    SetSimpleSettings();
                }
            }
        }
        private void SetSimpleSettings()
        {
            AlertsWindow.SetSimpleFontFamily(SimpleFontFamily);
            AlertsWindow.SetSimpleFontColor(SimpleFontColor);
            AlertsWindow.SetSimpleFontOutline(SimpleFontOutlineEnabled ? SimpleFontOutlineColor + " " + SimpleFontOutlineSize + "px" : "0px", SimpleFontOutlineEnabled ? SimpleFontOutlineSize + "px solid " + SimpleFontOutlineColor : "0px");
        }
        private void SetAdvancedSettings()
        {
            AlertsWindow.SetTitleFontFamily(TitleFontFamily);
            AlertsWindow.SetTitleColor(TitleColor);
            AlertsWindow.SetTitleOutline(TitleOutlineEnabled ? TitleOutlineColor + " " + TitleOutlineSize + "px" : "0px");

            AlertsWindow.SetDescriptionFontFamily(DescriptionFontFamily);
            AlertsWindow.SetDescriptionColor(DescriptionColor);
            AlertsWindow.SetDescriptionOutline(DescriptionOutlineEnabled ? DescriptionOutlineColor + " " + DescriptionOutlineSize + "px" : "0px");

            AlertsWindow.SetPointsFontFamily(PointsFontFamily);
            AlertsWindow.SetPointsColor(PointsColor);
            AlertsWindow.SetPointsOutline(PointsOutlineEnabled ? PointsOutlineColor + " " + PointsOutlineSize + "px" : "0px");

            AlertsWindow.SetLineColor(LineColor);
            AlertsWindow.SetLineOutline(LineOutlineEnabled ? LineOutlineSize + "px solid " + LineOutlineColor : "0px");
        }
        // Re-applies whichever style (core or subset) the achievement element has now.
        public void SetAchievementSettings() => SetAchievementSettings(AppliedSubsetStyle);
        private void SetAchievementSettings(bool subset)
        {
            AppliedSubsetStyle = subset;

            // File names go into a URL: escaped, a "#" or "?" in one is part of the name instead of ending the path.

            if (!UseCustomAchievementVideo)
            {
                AlertsWindow.SetAchievementVideo("https://appassets.video/achievement-notification.webm");
                AlertsWindow.SetAchievementLeft(-25);
                AlertsWindow.SetAchievementTop(5);
                AlertsWindow.SetAchievementWidth(1028);
            }
            else if (subset)
            {
                AlertsWindow.SetAchievementVideo("https://appassets.customsubset/" + Uri.EscapeDataString(new FileInfo(CustomSubsetFile).Name));
                AlertsWindow.SetAchievementLeft(CustomSubsetX);
                AlertsWindow.SetAchievementTop(CustomSubsetY);
                AlertsWindow.SetAchievementScale(CustomSubsetScale);
            }
            else
            {
                AlertsWindow.SetAchievementVideo("https://appassets.customachievement/" + Uri.EscapeDataString(new FileInfo(CustomAchievementFile).Name));
                AlertsWindow.SetAchievementLeft(CustomAchievementX);
                AlertsWindow.SetAchievementTop(CustomAchievementY);
                AlertsWindow.SetAchievementScale(CustomAchievementScale);
            }

            AlertsWindow.SetAchievementSubset(subset ? SubsetTitleColor : string.Empty);
        }
        public void SetMasterySettings()
        {
            AppliedCustomMastery = UseCustomMastery;
            bool useDefault = !AppliedCustomMastery;

            AlertsWindow.SetMasteryVideo(!useDefault ? "https://appassets.custommastery/" + Uri.EscapeDataString(new FileInfo(CustomMasteryFile).Name) : "https://appassets.video/mastery-notification.webm");
            AlertsWindow.SetMasteryLeft(!useDefault ? CustomMasteryX : -25);
            AlertsWindow.SetMasteryTop(!useDefault ? CustomMasteryY : 5);
            if (useDefault)
                AlertsWindow.SetMasteryWidth(1028);
            else
                AlertsWindow.SetMasteryScale(CustomMasteryScale);
        }
        public void SendAchievementNotification(Achievement achievement)
        {
            if (IsOpen)
            {
                AlertsWindow.StartAchievementAlert(achievement);
            }
        }
        public void SendMasteryNotification(GameInfo gameInfo)
        {
            if (IsOpen)
            {
                AlertsWindow.StartMasteryAlert(gameInfo);
            }
        }
        public void EnableAchievementEdit()
        {
            if (IsOpen)
            {
                // Edit mode positions the core custom video, whatever the last alert was.
                SetAchievementSettings(false);
                AlertsWindow.EnableAchievementEdit();
                IsEditingAchievement = true;
            }
        }
        public void DisableAchievementEdit()
        {
            if (IsOpen)
            {
                AlertsWindow.DisableAchievementEdit();
                IsEditingAchievement = false;
                IsPlaying = false;

                ResumeQueueAfterEdit();
            }
        }
        public void EnableMasteryEdit()
        {
            if (IsOpen)
            {
                AlertsWindow.EnableMasteryEdit();
                IsEditingAchievement = true;
            }
        }
        public void DisableMasteryEdit()
        {
            if (IsOpen)
            {
                AlertsWindow.DisableMasteryEdit();
                IsEditingAchievement = false;
                IsPlaying = false;

                ResumeQueueAfterEdit();
            }
        }
        // An alert that finished while editing skipped the timer restart (RunNotificationTask), so restart it here.
        private void ResumeQueueAfterEdit()
        {
            if (!NotificationsStopwatch.IsRunning)
                StartNewTimer();
        }

        /**
         * Variables
         */
        // Enabled with a missing file must fall back to default everywhere (video, position and timing alike).
        private bool UseCustomAchievement => CustomAchievementEnabled && File.Exists(CustomAchievementFile);
        private bool UseCustomMastery => CustomMasteryEnabled && File.Exists(CustomMasteryFile);
        private bool UseCustomSubset => CustomSubsetEnabled && File.Exists(CustomSubsetFile);
        private bool AppliedCustomMastery;
        // Whether the achievement element is styled for a subset alert (issue #43), and so which custom video it uses.
        private bool AppliedSubsetStyle;
        private bool UseCustomAchievementVideo => AppliedSubsetStyle ? UseCustomSubset : UseCustomAchievement;
        private AnimationDirection MasteryOutDirection => UseCustomMastery ? MasteryAnimationOut : AnimationDirection.UP;
        private AnimationDirection MasteryInDirection => UseCustomMastery ? MasteryAnimationIn : AnimationDirection.STATIC;
        private AnimationDirection AchievementOutDirection => !UseCustomAchievementVideo ? AnimationDirection.UP : AppliedSubsetStyle ? SubsetAnimationOut : AchievementAnimationOut;
        private AnimationDirection AchievementInDirection => !UseCustomAchievementVideo ? AnimationDirection.STATIC : AppliedSubsetStyle ? SubsetAnimationIn : AchievementAnimationIn;
        private int MasteryOutTime => UseCustomMastery ? CustomMasteryOutTime : 5200;
        private int MasteryInTime => UseCustomMastery ? CustomMasteryInTime : 0;
        private int MasteryOutSpeed => UseCustomMastery ? CustomMasteryOutSpeed : 700;
        private int MasteryInSpeed => UseCustomMastery ? CustomMasteryInSpeed : 0;
        private int AchievementOutTime => !UseCustomAchievementVideo ? 5200 : AppliedSubsetStyle ? CustomSubsetOutTime : CustomAchievementOutTime;
        private int AchievementInTime => !UseCustomAchievementVideo ? 0 : AppliedSubsetStyle ? CustomSubsetInTime : CustomAchievementInTime;
        private int AchievementOutSpeed => !UseCustomAchievementVideo ? 700 : AppliedSubsetStyle ? CustomSubsetOutSpeed : CustomAchievementOutSpeed;
        private int AchievementInSpeed => !UseCustomAchievementVideo ? 0 : AppliedSubsetStyle ? CustomSubsetInSpeed : CustomAchievementInSpeed;
        public bool AchievementAlertEnable
        {
            get => Settings.Default.alerts_achievement_enable;
            set
            {
                Settings.Default.alerts_achievement_enable = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool MasteryAlertEnable
        {
            get => Settings.Default.alerts_mastery_enable;
            set
            {
                Settings.Default.alerts_mastery_enable = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool AdvancedSettingsEnabled
        {
            get => Settings.Default.alerts_advanced_options_enabled;
            set
            {
                Settings.Default.alerts_advanced_options_enabled = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public FontFamily SimpleFontFamily
        {
            get
            {
                FontFamily[] familyArray = FontFamily.Families.ToArray();

                foreach (FontFamily font in familyArray)
                {
                    if (font.Name.Equals(Settings.Default.notification_font_family_name))
                    {
                        return font;
                    }
                }

                Settings.Default.notification_font_family_name = familyArray[0].Name;

                return familyArray[0];
            }
            set
            {
                Settings.Default.notification_font_family_name = value.Name;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string SimpleFontColor
        {
            get => Settings.Default.notification_font_color_hex_code;
            set
            {
                Settings.Default.notification_font_color_hex_code = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string SimpleFontOutlineColor
        {
            get => Settings.Default.notification_font_outline_color_hex;
            set
            {
                Settings.Default.notification_font_outline_color_hex = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int SimpleFontOutlineSize
        {
            get => Settings.Default.notification_font_outline_size;
            set
            {
                Settings.Default.notification_font_outline_size = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool SimpleFontOutlineEnabled
        {
            get => Settings.Default.notification_font_outline_enabled;
            set
            {
                Settings.Default.notification_font_outline_enabled = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public FontFamily TitleFontFamily
        {
            get
            {
                FontFamily[] familyArray = FontFamily.Families.ToArray();

                foreach (FontFamily font in familyArray)
                {
                    if (font.Name.Equals(Settings.Default.alerts_title_font_family))
                    {
                        return font;
                    }
                }
                Settings.Default.alerts_title_font_family = familyArray[0].Name;

                return familyArray[0];
            }
            set
            {
                Settings.Default.alerts_title_font_family = value.Name;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public FontFamily DescriptionFontFamily
        {
            get
            {
                FontFamily[] familyArray = FontFamily.Families.ToArray();

                foreach (FontFamily font in familyArray)
                {
                    if (font.Name.Equals(Settings.Default.alerts_description_font_family))
                    {
                        return font;
                    }
                }
                Settings.Default.alerts_description_font_family = familyArray[0].Name;

                return familyArray[0];
            }
            set
            {
                Settings.Default.alerts_description_font_family = value.Name;
                Settings.Default.Save();

                SetAllSettings();
            }
        }

        public FontFamily PointsFontFamily
        {
            get
            {
                FontFamily[] familyArray = FontFamily.Families.ToArray();

                foreach (FontFamily font in familyArray)
                {
                    if (font.Name.Equals(Settings.Default.alerts_points_font_family))
                    {
                        return font;
                    }
                }
                Settings.Default.alerts_points_font_family = familyArray[0].Name;

                return familyArray[0];
            }
            set
            {
                Settings.Default.alerts_points_font_family = value.Name;
                Settings.Default.Save();

                SetAllSettings();
            }
        }

        public string TitleColor
        {
            get => Settings.Default.alerts_title_color;
            set
            {
                Settings.Default.alerts_title_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string DescriptionColor
        {
            get => Settings.Default.alerts_description_color;
            set
            {
                Settings.Default.alerts_description_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string PointsColor
        {
            get => Settings.Default.alerts_points_color;
            set
            {
                Settings.Default.alerts_points_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string LineColor
        {
            get => Settings.Default.alerts_line_color;
            set
            {
                Settings.Default.alerts_line_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool TitleOutlineEnabled
        {
            get => Settings.Default.alerts_title_outline_enabled;
            set
            {
                Settings.Default.alerts_title_outline_enabled = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool DescriptionOutlineEnabled
        {
            get => Settings.Default.alerts_description_outline_enabled;
            set
            {
                Settings.Default.alerts_description_outline_enabled = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool PointsOutlineEnabled
        {
            get => Settings.Default.alerts_points_outline_enabled;
            set
            {
                Settings.Default.alerts_points_outline_enabled = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool LineOutlineEnabled
        {
            get => Settings.Default.alerts_line_outline_enabled;
            set
            {
                Settings.Default.alerts_line_outline_enabled = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string TitleOutlineColor
        {
            get => Settings.Default.alerts_title_outline_color;
            set
            {
                Settings.Default.alerts_title_outline_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string DescriptionOutlineColor
        {
            get => Settings.Default.alerts_description_outline_color;
            set
            {
                Settings.Default.alerts_description_outline_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string PointsOutlineColor
        {
            get => Settings.Default.alerts_points_outline_color;
            set
            {
                Settings.Default.alerts_points_outline_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string LineOutlineColor
        {
            get => Settings.Default.alerts_line_outline_color;
            set
            {
                Settings.Default.alerts_line_outline_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int TitleOutlineSize
        {
            get => Settings.Default.alerts_title_outline_size;
            set
            {
                Settings.Default.alerts_title_outline_size = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int DescriptionOutlineSize
        {
            get => Settings.Default.alerts_description_outline_size;
            set
            {
                Settings.Default.alerts_description_outline_size = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int PointsOutlineSize
        {
            get => Settings.Default.alerts_points_outline_size;
            set
            {
                Settings.Default.alerts_points_outline_size = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int LineOutlineSize
        {
            get => Settings.Default.alerts_line_outline_size;
            set
            {
                Settings.Default.alerts_line_outline_size = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool BorderEnabled
        {
            get => Settings.Default.notifications_border_enable;
            set
            {
                Settings.Default.notifications_border_enable = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string BorderBackgroundColor
        {
            get => Settings.Default.notifications_background_color;
            set
            {
                Settings.Default.notifications_background_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public string WindowBackgroundColor
        {
            get => Settings.Default.alerts_window_background_color;
            set
            {
                Settings.Default.alerts_window_background_color = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool WindowTransparent
        {
            get => Settings.Default.alerts_window_background_transparent;
            set
            {
                Settings.Default.alerts_window_background_transparent = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public bool CustomAchievementEnabled
        {
            get => Settings.Default.notification_custom_achievement_enable;
            set
            {
                Settings.Default.notification_custom_achievement_enable = value;
                Settings.Default.Save();

                if (IsOpen && value)
                {
                    AlertsWindow.SetCustomAchievementDirectorMapping();
                }

                SetAllSettings();
            }
        }
        public bool CustomMasteryEnabled
        {
            get => Settings.Default.notification_custom_mastery_enable;
            set
            {
                Settings.Default.notification_custom_mastery_enable = value;
                Settings.Default.Save();

                if (IsOpen && value)
                {
                    AlertsWindow.SetCustomMasteryDirectorMapping();
                }

                SetAllSettings();

            }
        }
        public int CustomAchievementX
        {
            get => Settings.Default.notification_custom_achievement_x;
            set
            {
                Settings.Default.notification_custom_achievement_x = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomAchievementY
        {
            get => Settings.Default.notification_custom_achievement_y;
            set
            {
                Settings.Default.notification_custom_achievement_y = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomMasteryX
        {
            get => Settings.Default.notification_custom_mastery_x;
            set
            {
                Settings.Default.notification_custom_mastery_x = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomMasteryY
        {
            get => Settings.Default.notification_custom_mastery_y;
            set
            {
                Settings.Default.notification_custom_mastery_y = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public decimal CustomAchievementScale
        {
            get => Settings.Default.notification_custom_achievement_scale;
            set
            {
                Settings.Default.notification_custom_achievement_scale = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public decimal CustomMasteryScale
        {
            get => Settings.Default.notification_custom_mastery_scale;
            set
            {
                Settings.Default.notification_custom_mastery_scale = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomAchievementInTime
        {
            get => Settings.Default.notification_custom_achievement_fade_in;
            set
            {
                Settings.Default.notification_custom_achievement_fade_in = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomAchievementOutTime
        {
            get => Settings.Default.notification_custom_achievement_fade_out;
            set
            {
                Settings.Default.notification_custom_achievement_fade_out = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomMasteryInTime
        {
            get => Settings.Default.notification_custom_mastery_fade_in;
            set
            {
                Settings.Default.notification_custom_mastery_fade_in = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomMasteryOutTime
        {
            get => Settings.Default.notification_custom_mastery_fade_out;
            set
            {
                Settings.Default.notification_custom_mastery_fade_out = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomAchievementInSpeed
        {
            get => Settings.Default.alerts_custom_achievement_in_speed;
            set
            {
                Settings.Default.alerts_custom_achievement_in_speed = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomAchievementOutSpeed
        {
            get => Settings.Default.alerts_custom_achievement_out_speed;
            set
            {
                Settings.Default.alerts_custom_achievement_out_speed = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomMasteryInSpeed
        {
            get => Settings.Default.alerts_custom_mastery_in_speed;
            set
            {
                Settings.Default.alerts_custom_mastery_in_speed = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public int CustomMasteryOutSpeed
        {
            get => Settings.Default.alerts_custom_mastery_out_speed;
            set
            {
                Settings.Default.alerts_custom_mastery_out_speed = value;
                Settings.Default.Save();

                SetAllSettings();
            }
        }
        public AnimationDirection AchievementAnimationIn
        {
            get
            {
                switch (Settings.Default.notifications_achievement_in_animation)
                {
                    case "DOWN":
                        return AnimationDirection.DOWN;
                    case "LEFT":
                        return AnimationDirection.LEFT;
                    case "RIGHT":
                        return AnimationDirection.RIGHT;
                    case "UP":
                        return AnimationDirection.UP;
                }
                return AnimationDirection.STATIC;
            }
            set
            {
                Settings.Default.notifications_achievement_in_animation = value.ToString();
                Settings.Default.Save();
            }
        }
        public AnimationDirection AchievementAnimationOut
        {
            get
            {
                switch (Settings.Default.notifications_achievement_out_animation)
                {
                    case "DOWN":
                        return AnimationDirection.DOWN;
                    case "LEFT":
                        return AnimationDirection.LEFT;
                    case "RIGHT":
                        return AnimationDirection.RIGHT;
                    case "UP":
                        return AnimationDirection.UP;
                }
                return AnimationDirection.STATIC;
            }
            set
            {
                Settings.Default.notifications_achievement_out_animation = value.ToString();
                Settings.Default.Save();
            }
        }
        public AnimationDirection MasteryAnimationIn
        {
            get
            {
                switch (Settings.Default.notifications_mastery_in_animation)
                {
                    case "DOWN":
                        return AnimationDirection.DOWN;
                    case "LEFT":
                        return AnimationDirection.LEFT;
                    case "RIGHT":
                        return AnimationDirection.RIGHT;
                    case "UP":
                        return AnimationDirection.UP;
                }
                return AnimationDirection.STATIC;
            }
            set
            {
                Settings.Default.notifications_mastery_in_animation = value.ToString();
                Settings.Default.Save();
            }
        }
        public AnimationDirection MasteryAnimationOut
        {
            get
            {
                switch (Settings.Default.notifications_mastery_out_animation)
                {
                    case "DOWN":
                        return AnimationDirection.DOWN;
                    case "LEFT":
                        return AnimationDirection.LEFT;
                    case "RIGHT":
                        return AnimationDirection.RIGHT;
                    case "UP":
                        return AnimationDirection.UP;
                }
                return AnimationDirection.STATIC;
            }
            set
            {
                Settings.Default.notifications_mastery_out_animation = value.ToString();
                Settings.Default.Save();
            }
        }
        public string CustomAchievementFile
        {
            get => Settings.Default.notification_custom_achievement_file;
            set
            {
                Settings.Default.notification_custom_achievement_file = value;
                Settings.Default.Save();

                // The new file may live in another folder: remap the virtual host or the video 404s.
                if (IsOpen && CustomAchievementEnabled)
                {
                    AlertsWindow.SetCustomAchievementDirectorMapping();
                }

                SetAllSettings();
            }
        }
        public string CustomMasteryFile
        {
            get => Settings.Default.notification_custom_mastery_file;
            set
            {
                Settings.Default.notification_custom_mastery_file = value;
                Settings.Default.Save();

                if (IsOpen && CustomMasteryEnabled)
                {
                    AlertsWindow.SetCustomMasteryDirectorMapping();
                }

                SetAllSettings();
            }
        }
        public bool AutoLaunch
        {
            get => Settings.Default.auto_notifications;
            set
            {
                Settings.Default.auto_notifications = value;
                Settings.Default.Save();
            }
        }

        // Subset alerts (issue #43): a title colour, plus an optional custom video with its own position and timing.
        public bool SubsetAlertEnabled
        {
            get => Settings.Default.alerts_subset_enable;
            set { Settings.Default.alerts_subset_enable = value; Settings.Default.Save(); }
        }
        public string SubsetTitleColor
        {
            get => Settings.Default.alerts_subset_title_color;
            set { Settings.Default.alerts_subset_title_color = value; Settings.Default.Save(); SetAllSettings(); }
        }
        public bool CustomSubsetEnabled
        {
            get => Settings.Default.alerts_subset_custom_enable;
            set
            {
                Settings.Default.alerts_subset_custom_enable = value;
                Settings.Default.Save();

                if (IsOpen && value)
                    AlertsWindow.SetCustomSubsetDirectorMapping();

                SetAllSettings();
            }
        }
        public string CustomSubsetFile
        {
            get => Settings.Default.alerts_subset_custom_file;
            set
            {
                Settings.Default.alerts_subset_custom_file = value;
                Settings.Default.Save();

                if (IsOpen && CustomSubsetEnabled)
                    AlertsWindow.SetCustomSubsetDirectorMapping();

                SetAllSettings();
            }
        }
        public int CustomSubsetX
        {
            get => Settings.Default.alerts_subset_custom_x;
            set { Settings.Default.alerts_subset_custom_x = value; Settings.Default.Save(); SetAllSettings(); }
        }
        public int CustomSubsetY
        {
            get => Settings.Default.alerts_subset_custom_y;
            set { Settings.Default.alerts_subset_custom_y = value; Settings.Default.Save(); SetAllSettings(); }
        }
        public decimal CustomSubsetScale
        {
            get => Settings.Default.alerts_subset_custom_scale;
            set { Settings.Default.alerts_subset_custom_scale = value; Settings.Default.Save(); SetAllSettings(); }
        }
        public int CustomSubsetInTime
        {
            get => Settings.Default.alerts_subset_custom_in_time;
            set { Settings.Default.alerts_subset_custom_in_time = value; Settings.Default.Save(); }
        }
        public int CustomSubsetOutTime
        {
            get => Settings.Default.alerts_subset_custom_out_time;
            set { Settings.Default.alerts_subset_custom_out_time = value; Settings.Default.Save(); }
        }
        public int CustomSubsetInSpeed
        {
            get => Settings.Default.alerts_subset_custom_in_speed;
            set { Settings.Default.alerts_subset_custom_in_speed = value; Settings.Default.Save(); }
        }
        public int CustomSubsetOutSpeed
        {
            get => Settings.Default.alerts_subset_custom_out_speed;
            set { Settings.Default.alerts_subset_custom_out_speed = value; Settings.Default.Save(); }
        }
        public AnimationDirection SubsetAnimationIn
        {
            get => ParseDirection(Settings.Default.alerts_subset_in_animation, AnimationDirection.STATIC);
            set { Settings.Default.alerts_subset_in_animation = value.ToString(); Settings.Default.Save(); }
        }
        public AnimationDirection SubsetAnimationOut
        {
            get => ParseDirection(Settings.Default.alerts_subset_out_animation, AnimationDirection.UP);
            set { Settings.Default.alerts_subset_out_animation = value.ToString(); Settings.Default.Save(); }
        }
        // Enum.TryParse also takes any number ("9"): only a named direction counts.
        private static AnimationDirection ParseDirection(string stored, AnimationDirection fallback)
        {
            return Enum.TryParse(stored, out AnimationDirection value) && Enum.IsDefined(typeof(AnimationDirection), value) ? value : fallback;
        }
    }
}
