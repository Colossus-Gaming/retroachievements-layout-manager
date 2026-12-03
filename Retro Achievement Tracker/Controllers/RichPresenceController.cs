using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Properties;
using System.Drawing;
using System.Linq;

namespace Retro_Achievement_Tracker.Controllers
{
    // Issue #37: shows the user's Rich Presence text (API_GetUserSummary "RichPresenceMsg").
    public sealed class RichPresenceController
    {
        private static readonly RichPresenceController instance = new RichPresenceController();
        private static RichPresenceWindow RichPresenceWindow;

        public bool IsOpen;
        private string message;

        private RichPresenceController()
        {
            RichPresenceWindow = new RichPresenceWindow();
        }
        public static RichPresenceController Instance
        {
            get
            {
                return instance;
            }
        }
        public void Close()
        {
            RichPresenceWindow.Close();
        }
        public void Show()
        {
            if (!IsOpen)
            {
                if (RichPresenceWindow == null || RichPresenceWindow.IsDisposed)
                {
                    RichPresenceWindow = new RichPresenceWindow();
                }
                RichPresenceWindow.Show();
            }
        }
        // Call from the UI thread on every user summary poll. Safe while the window is closed.
        public void SetRichPresence(string value)
        {
            value = value ?? string.Empty;

            if (value.Equals(message))
            {
                return;
            }
            message = value;

            StreamLabelController.Instance.EnqueueRichPresence(value);

            if (IsOpen)
            {
                RichPresenceWindow.SetMessage(value);
            }
        }
        public void UpdateRichPresence()
        {
            if (IsOpen)
            {
                RichPresenceWindow.AssignJavaScriptVariables();

                SetAllSettings();

                RichPresenceWindow.SetMessage(message ?? string.Empty);
                RichPresenceWindow.SetClientSize();
            }
        }
        private void SetAllSettings()
        {
            RichPresenceWindow.SetWindowBackgroundColor(WindowBackgroundColor, WindowTransparent);
            RichPresenceWindow.SetFontFamily(FontFamily);
            RichPresenceWindow.SetFontColor(FontColor);
        }
        public string WindowBackgroundColor
        {
            get => Settings.Default.rich_presence_window_background_color;
            set
            {
                Settings.Default.rich_presence_window_background_color = value;
                Settings.Default.Save();

                if (IsOpen)
                {
                    RichPresenceWindow.SetWindowBackgroundColor(value, WindowTransparent);
                }
            }
        }
        public bool WindowTransparent
        {
            get => Settings.Default.rich_presence_window_background_transparent;
            set
            {
                Settings.Default.rich_presence_window_background_transparent = value;
                Settings.Default.Save();

                if (IsOpen)
                {
                    RichPresenceWindow.SetWindowBackgroundColor(WindowBackgroundColor, value);
                }
            }
        }
        public FontFamily FontFamily
        {
            get
            {
                FontFamily[] familyArray = FontFamily.Families.ToArray();

                foreach (FontFamily font in familyArray)
                {
                    if (font.Name.Equals(Settings.Default.rich_presence_font_family_name))
                    {
                        return font;
                    }
                }
                Settings.Default.rich_presence_font_family_name = familyArray[0].Name;

                return familyArray[0];
            }
            set
            {
                Settings.Default.rich_presence_font_family_name = value.Name;
                Settings.Default.Save();

                if (IsOpen)
                {
                    RichPresenceWindow.SetFontFamily(value);
                }
            }
        }
        public string FontColor
        {
            get => Settings.Default.rich_presence_font_color_hex_code;
            set
            {
                Settings.Default.rich_presence_font_color_hex_code = value;
                Settings.Default.Save();

                if (IsOpen)
                {
                    RichPresenceWindow.SetFontColor(value);
                }
            }
        }
        public bool AutoLaunch
        {
            get => Settings.Default.auto_rich_presence;
            set
            {
                Settings.Default.auto_rich_presence = value;
                Settings.Default.Save();
            }
        }
    }
}
