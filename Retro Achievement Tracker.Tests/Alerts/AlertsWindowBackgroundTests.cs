using Microsoft.Web.WebView2.WinForms;
using NUnit.Framework;
using Retro_Achievement_Tracker.Forms;
using Retro_Achievement_Tracker.Tests.Support;
using System.Drawing;
using System.Reflection;

namespace Retro_Achievement_Tracker.Tests.Alerts
{
    // MediaHelper.SetWindowBackground on an Alerts window whose WebView2 isn't initialised yet: the controller
    // calls it before Show(), so the window never paints white first. The page side is in AlertsPageTests.
    [TestFixture]
    public class AlertsWindowBackgroundTests
    {
        private static readonly int Key = Color.FromArgb(1, 0, 1).ToArgb();

        private AlertsWindow window;

        [SetUp]
        public void SetUp() => window = UiThread.Invoke(() => new AlertsWindow());

        [TearDown]
        public void TearDown() => UiThread.Invoke(() => window.Dispose());

        private static WebView2 WebView(AlertsWindow form) => (WebView2)typeof(AlertsWindow).GetField("webView21", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);

        // Form back colour, form colour key and WebView default background, after setting the background.
        private (Color back, Color key, Color webView) Apply(string color, bool transparent) => UiThread.Invoke(() =>
        {
            window.SetWindowBackgroundColor(color, transparent);
            return (window.BackColor, window.TransparencyKey, WebView(window).DefaultBackgroundColor);
        });

        [Test]
        public void Transparent_KeysOutTheColourKey()
        {
            (Color back, Color key, Color webView) = Apply("#00FF00", true);

            Assert.That(back.ToArgb(), Is.EqualTo(Key));
            Assert.That(key.ToArgb(), Is.EqualTo(Key));
            Assert.That(webView.A, Is.Zero, "the WebView lets the form show through");
        }

        [Test]
        public void Opaque_NoColourKey()
        {
            Apply("#00FF00", true);

            (Color back, Color key, Color webView) = Apply("#00FF00", false);

            Assert.That(key, Is.EqualTo(Color.Empty));
            Assert.That(back.ToArgb(), Is.Not.EqualTo(Key));
            Assert.That(webView.ToArgb(), Is.EqualTo(Color.White.ToArgb()), "the page paints the chosen colour once it has loaded");
        }

        [Test]
        public void BeforeTheWebViewExists_DoesNotThrow()
        {
            Assert.That(UiThread.Invoke(() => WebView(window).CoreWebView2), Is.Null);

            Apply("#123456", false); // throws on failure
            Apply("#123456", true); // throws on failure
        }

        [Test]
        public void ClosedWindow_IsLeftAlone()
        {
            UiThread.Invoke(() => window.Dispose());

            UiThread.Invoke(() => window.SetWindowBackgroundColor("#123456", true)); // throws on failure
        }
    }
}
