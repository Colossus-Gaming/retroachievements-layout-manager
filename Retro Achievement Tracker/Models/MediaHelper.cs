using Microsoft.Web.WebView2.WinForms;
using System.Drawing;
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
        // (anti-aliased edges) are blended with the key colour first. The key is near-black, not magenta:
        // several default colours are #FF00FF and would be cut out, and a dark fringe shows less than pink.
        private static readonly Color TransparentKey = Color.FromArgb(1, 0, 1);
        internal static void SetWindowBackground(Form form, WebView2 webView, string color, bool transparent)
        {
            // Some controllers (Focus) apply settings while their window is closed.
            if (form.IsDisposed)
            {
                return;
            }

            form.BackColor = transparent ? TransparentKey : Color.Empty;
            form.TransparencyKey = transparent ? TransparentKey : Color.Empty;
            webView.DefaultBackgroundColor = transparent ? Color.Transparent : Color.White;

            // Controllers also call this before Show(), so the window never paints white first; the page comes later.
            if (webView.CoreWebView2 != null)
                webView.ExecuteScriptAsync(string.Format("setWindowBackgroundColor(\"{0}\");", transparent ? "transparent" : color));
        }
    }
}
