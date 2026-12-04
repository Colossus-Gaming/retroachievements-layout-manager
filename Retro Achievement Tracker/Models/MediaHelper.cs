using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
            TransparentFrame.Set(form, transparent);

            // Controllers also call this before Show(), so the window never paints white first; the page comes later.
            if (webView.CoreWebView2 != null)
                webView.ExecuteScriptAsync(string.Format("setWindowBackgroundColor(\"{0}\");", transparent ? "transparent" : color));
        }

        // With the colour key on, Windows draws the window frame's outline two pixels wide, so its inner pixel lands on the
        // edge of the client area: an OBS "client area" capture showed a faint line on the left, right and bottom, and the
        // rounded bottom corners reached in further. While transparent, the client area moves in one pixel from the frame on
        // those sides and the corners stay square. The title bar, moving and closing are unchanged. Windows 10 ignores the
        // corner setting.
        private sealed class TransparentFrame : NativeWindow
        {
            private static readonly ConditionalWeakTable<Form, TransparentFrame> frames = new ConditionalWeakTable<Form, TransparentFrame>();
            private readonly Form form;
            private bool inset;

            public static void Set(Form form, bool transparent) => frames.GetValue(form, x => new TransparentFrame(x)).Apply(transparent, false);

            private TransparentFrame(Form form)
            {
                this.form = form;
                // Before Show() the window doesn't exist yet; it is also created again after some property changes.
                form.HandleCreated += (sender, e) => { if (inset) Apply(true, true); };
            }

            private void Apply(bool transparent, bool created)
            {
                if (transparent == inset && !created)
                    return;
                inset = transparent;
                if (!form.IsHandleCreated)
                    return;
                if (Handle != form.Handle)
                {
                    if (Handle != IntPtr.Zero)
                        ReleaseHandle();
                    AssignHandle(form.Handle);
                }

                int corners = inset ? DWMWCP_DONOTROUND : DWMWCP_DEFAULT;
                DwmSetWindowAttribute(form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));
                // Asks for WM_NCCALCSIZE again, so the client area follows.
                SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                // lParam starts with the proposed client rectangle (alone, or as NCCALCSIZE_PARAMS.rgrc[0]).
                if (m.Msg == WM_NCCALCSIZE && inset)
                {
                    RECT client = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                    client.Left += 1;
                    client.Right -= 1;
                    client.Bottom -= 1;
                    Marshal.StructureToPtr(client, m.LParam, false);
                }
            }

            private const int WM_NCCALCSIZE = 0x0083;
            private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_DEFAULT = 0, DWMWCP_DONOTROUND = 1;
            private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;

            [StructLayout(LayoutKind.Sequential)]
            private struct RECT { public int Left, Top, Right, Bottom; }
            [DllImport("dwmapi.dll")]
            private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
            [DllImport("user32.dll")]
            private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        }
    }
}
