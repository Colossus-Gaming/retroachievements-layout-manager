using MediaToolkit;
using MediaToolkit.Model;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Models
{
    class MediaHelper
    {
        internal static string HexConverter(Color color)
        {
            return "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
        }

        // Issues #33/#36: "transparent" lets OBS show what is behind the overlay, so nobody has to
        // chroma-key a colour that is also in the achievement icons. The page background goes
        // transparent, the WebView shows the form through it, and the form colour is keyed out.
        // ponytail: on/off only. A colour key has no partial alpha, so semi-transparent pixels
        // (anti-aliased edges) are blended with magenta before the key is applied.
        internal static void SetWindowBackground(Form form, WebView2 webView, string color, bool transparent)
        {
            // Some controllers (Focus) apply settings while their window is closed.
            if (form.IsDisposed)
            {
                return;
            }

            form.BackColor = transparent ? Color.Magenta : Color.Empty;
            form.TransparencyKey = transparent ? Color.Magenta : Color.Empty;
            webView.DefaultBackgroundColor = transparent ? Color.Transparent : Color.White;
            webView.ExecuteScriptAsync(string.Format("setWindowBackgroundColor(\"{0}\");", transparent ? "transparent" : color));
        }

        internal static decimal GetVideoWidth(string input)
        {
            if (File.Exists(input))
            {
                var inputFile = new MediaFile { Filename = input };
                using (var engine = new Engine())
                {
                    engine.GetMetadata(inputFile);
                }
                // Metadata is null when MediaToolkit can't parse the file (NullReferenceException in issue #35).
                var frameSize = inputFile.Metadata?.VideoData?.FrameSize;
                int x = frameSize?.IndexOf("x") ?? -1;

                return x > 0 ? Convert.ToInt32(frameSize.Substring(0, x)) : 0;
            }
            return 0;
        }

        internal static int GetVideoDuration(string input)
        {
            if (File.Exists(input))
            {
                var inputFile = new MediaFile { Filename = input };

                using (var engine = new Engine())
                {
                    engine.GetMetadata(inputFile);
                }
                return Convert.ToInt32(inputFile.Metadata.Duration.TotalMilliseconds, CultureInfo.CurrentCulture);
            }
            return 0;
        }
    }
}
