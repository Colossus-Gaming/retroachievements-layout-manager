using NUnit.Framework;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // The transparent background option (#33/#36), checked the same way on every overlay window.
    internal static class Transparency
    {
        public struct Keying
        {
            public Color BackColor;
            public Color TransparencyKey;
            public Color WebViewBackground;
        }

        public static Keying Read(Form window) => UiThread.Invoke(() => ReadNow(window));

        private static Keying ReadNow(Form window) => new Keying
        {
            BackColor = window.BackColor,
            TransparencyKey = window.TransparencyKey,
            WebViewBackground = Overlay.WebViewOf(window).DefaultBackgroundColor
        };

        // Every overlay window has its own SetWindowBackgroundColor(string, bool).
        public static void SetBackground(Form window, string color, bool transparent)
        {
            UiThread.Invoke(() => window.GetType().GetMethod("SetWindowBackgroundColor").Invoke(window, new object[] { color, transparent }));
        }

        // On a window whose WebView2 has not started (the controllers call it before Show): no exception, and the
        // form is keyed out, or not.
        public static void BeforeWebViewStarts<TWindow>() where TWindow : Form, new()
        {
            TWindow window = UiThread.Invoke(() => new TWindow());
            try
            {
                Assert.That(UiThread.Invoke(() => Overlay.WebViewOf(window).CoreWebView2), Is.Null, "precondition: WebView2 not started");

                SetBackground(window, "#00FF00", true); // throws if it cannot run before the WebView2 starts
                Keying transparent = Read(window);
                Assert.That(transparent.BackColor, Is.EqualTo(Overlay.ColorKey), "transparent: BackColor is the colour key");
                Assert.That(transparent.TransparencyKey, Is.EqualTo(Overlay.ColorKey), "transparent: the colour key is keyed out");
                Assert.That(transparent.WebViewBackground.A, Is.Zero, "transparent: the WebView shows the form through");

                SetBackground(window, "#00FF00", false);
                Keying opaque = Read(window);
                Assert.That(opaque.TransparencyKey, Is.EqualTo(Color.Empty), "opaque: nothing keyed out");
                Assert.That(opaque.BackColor, Is.Not.EqualTo(Overlay.ColorKey), "opaque: BackColor is no longer the key");
                Assert.That(opaque.WebViewBackground.ToArgb(), Is.EqualTo(Color.White.ToArgb()), "opaque: WebView paints white until the page loads");
            }
            finally
            {
                UiThread.Invoke(() => window.Dispose());
            }
        }

        // The controller's Show() keys the window out before it becomes visible (no white or magenta flash), and the
        // page background goes transparent once it has loaded.
        public static Form ShowAppliesSavedTransparency<TController>(Action<bool> setTransparent, Action show, Func<bool> isOpen)
        {
            UiThread.Invoke(() => setTransparent(true));

            Form window = Overlay.FreshWindow<TController>();
            Keying? atFirstVisible = null;
            UiThread.Invoke(() => window.VisibleChanged += (s, e) =>
            {
                if (window.Visible && atFirstVisible == null)
                    atFirstVisible = ReadNow(window);
            });

            Form opened = Overlay.Open<TController>(show, isOpen);
            Assert.That(opened, Is.SameAs(window));
            Assert.That(atFirstVisible, Is.Not.Null, "the window never became visible");
            Assert.That(atFirstVisible.Value.TransparencyKey, Is.EqualTo(Overlay.ColorKey), "keyed out before it was visible");
            Assert.That(atFirstVisible.Value.BackColor, Is.EqualTo(Overlay.ColorKey));
            Assert.That(atFirstVisible.Value.WebViewBackground.A, Is.Zero);

            Assert.That(Overlay.Await(window, Js.BodyBackground, "transparent"), Is.EqualTo("transparent"), "page background");
            return window;
        }

        // Opaque paints the page in the chosen colour; switching while open re-keys the window both ways.
        public static Form OpaqueThenToggle<TController>(Action<string> setColor, Action<bool> setTransparent, Action show, Func<bool> isOpen)
        {
            UiThread.Invoke(() =>
            {
                setColor("#123456");
                setTransparent(false);
            });

            Form window = Overlay.Open<TController>(show, isOpen);
            Assert.That(Overlay.Await(window, Js.BodyBackground, "rgb(18, 52, 86)"), Is.EqualTo("rgb(18, 52, 86)"), "opaque page background is the chosen colour");
            Assert.That(Read(window).TransparencyKey, Is.EqualTo(Color.Empty), "opaque: nothing keyed out");

            UiThread.Invoke(() => setTransparent(true));
            Assert.That(Overlay.Await(window, Js.BodyBackground, "transparent"), Is.EqualTo("transparent"), "switched to transparent");
            Assert.That(Read(window).TransparencyKey, Is.EqualTo(Overlay.ColorKey));
            Assert.That(Read(window).BackColor, Is.EqualTo(Overlay.ColorKey));

            UiThread.Invoke(() => setTransparent(false));
            Assert.That(Overlay.Await(window, Js.BodyBackground, "rgb(18, 52, 86)"), Is.EqualTo("rgb(18, 52, 86)"), "switched back to opaque");
            Assert.That(Read(window).TransparencyKey, Is.EqualTo(Color.Empty));
            return window;
        }
    }
}
