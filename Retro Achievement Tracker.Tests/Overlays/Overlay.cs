using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using NUnit.Framework;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // Looks at an overlay the way a viewer would: the page inside the window's WebView2. Every call runs on the
    // shared UI thread; assertions stay on the test thread.
    internal static class Overlay
    {
        public const int TimeoutMs = 15000;

        // MediaHelper's colour key for "transparent" (#33/#36).
        public static readonly Color ColorKey = Color.FromArgb(1, 0, 1);

        // ---- Windows ---------------------------------------------------------------------------------------------

        // The private static field where a controller keeps its window.
        public static FieldInfo WindowField<TController>()
        {
            return typeof(TController).GetFields(BindingFlags.NonPublic | BindingFlags.Static).Single(x => typeof(Form).IsAssignableFrom(x.FieldType));
        }

        public static Form WindowOf<TController>()
        {
            FieldInfo field = WindowField<TController>();
            return UiThread.Invoke(() => (Form)field.GetValue(null));
        }

        // A window that was never shown, in the controller's field, like the one the controller creates when the
        // previous one was closed. Lets a test watch it before the controller shows it.
        public static Form FreshWindow<TController>()
        {
            FieldInfo field = WindowField<TController>();
            return UiThread.Invoke(() =>
            {
                Form current = (Form)field.GetValue(null);
                if (current != null && !current.IsDisposed && current.IsHandleCreated)
                    throw new InvalidOperationException(typeof(TController).Name + " still has its window on screen");
                if (current == null || current.IsDisposed)
                {
                    current = (Form)Activator.CreateInstance(field.FieldType);
                    field.SetValue(null, current);
                }
                return current;
            });
        }

        public static WebView2 WebViewOf(Form window)
        {
            return (WebView2)window.GetType().GetField("webView21", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(window);
        }

        // Shows the window through its controller and waits for the page to load (the controller marks itself open
        // from NavigationCompleted).
        public static Form Open<TController>(Action show, Func<bool> isOpen)
        {
            WarmUp();
            UiThread.Invoke(show);
            bool opened = UiThread.Run(() => UiThread.WaitFor(isOpen, OpenTimeoutMs), OpenTimeoutMs / 1000 + 30);
            Assert.That(opened, Is.True, typeof(TController).Name + ": the window did not finish loading");
            return WindowOf<TController>();
        }

        // Starting the WebView2 browser process is the slow part of opening a window (seconds, more under load).
        // One hidden WebView2 on the default environment, kept for the whole run, lets every overlay window join
        // a running browser instead of starting one.
        private static Form warm;

        // The first start of the browser process can take tens of seconds on a loaded machine; page checks use
        // TimeoutMs.
        public const int OpenTimeoutMs = 60000;

        public static void WarmUp()
        {
            UiThread.Run(async () =>
            {
                if (warm == null)
                {
                    warm = new Form
                    {
                        Text = "WebView2 warm-up",
                        ShowInTaskbar = false,
                        FormBorderStyle = FormBorderStyle.None,
                        StartPosition = FormStartPosition.Manual,
                        Location = new Point(-3000, -3000),
                        Size = new Size(16, 16)
                    };
                    WebView2 view = new WebView2 { Dock = DockStyle.Fill };
                    warm.Controls.Add(view);
                    warm.Show();
                    await view.EnsureCoreWebView2Async(null);
                    view.NavigateToString("<html><body></body></html>");
                }
                return true;
            }, OpenTimeoutMs / 1000 + 30);
        }

        // Closes whatever the controller has on screen, opened or still loading.
        public static void Close<TController>(Func<bool> isOpen)
        {
            UiThread.Run(async () =>
            {
                Form window = (Form)WindowField<TController>().GetValue(null);
                bool shown = window != null && !window.IsDisposed && window.IsHandleCreated;
                if (shown)
                {
                    // A window still initialising its WebView2 would throw when that finishes on a disposed control.
                    await UiThread.WaitFor(() => window.IsDisposed || WebViewOf(window).CoreWebView2 != null, TimeoutMs);
                    if (!window.IsDisposed)
                        window.Close();
                }
                await UiThread.WaitFor(() => !isOpen(), TimeoutMs);
                // What the close set off (handlers awaiting the closed WebView2) runs now, so the errors it throws
                // are there for the caller's TakeUiErrors.
                if (shown)
                    await Task.Delay(250);
                return true;
            });
        }

        // ---- Page ------------------------------------------------------------------------------------------------

        // A JavaScript expression evaluated in the page, JSON-decoded.
        public static T Eval<T>(Form window, string expression)
        {
            return UiThread.Run(async () => JsonConvert.DeserializeObject<T>(await WebViewOf(window).ExecuteScriptAsync(expression)));
        }

        // Evaluates `expression` until `condition` holds or time is up, and returns the last value, so a failed
        // assertion shows what the page had.
        public static T Poll<T>(Form window, string expression, Func<T, bool> condition, int timeoutMs = TimeoutMs)
        {
            return UiThread.Run(async () =>
            {
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                while (true)
                {
                    T value = JsonConvert.DeserializeObject<T>(await WebViewOf(window).ExecuteScriptAsync(expression));
                    if (condition(value) || DateTime.UtcNow > deadline)
                        return value;
                    await Task.Delay(50);
                }
            }, timeoutMs / 1000 + 30);
        }

        public static T Await<T>(Form window, string expression, T expected, int timeoutMs = TimeoutMs)
        {
            return Poll<T>(window, expression, x => EqualityComparer<T>.Default.Equals(x, expected), timeoutMs);
        }

        public static string[] AwaitAll(Form window, string expression, string[] expected, int timeoutMs = TimeoutMs)
        {
            return Poll<string[]>(window, expression, x => x != null && x.SequenceEqual(expected), timeoutMs);
        }

        // ---- UI thread errors ------------------------------------------------------------------------------------

        // Exceptions thrown on the UI thread outside any test call (async void handlers, WebView2 callbacks). The
        // app has no handler for these: a user would get the WinForms crash dialog. In a test run that dialog
        // would hang or kill the test host, so once installed the handler stays for the rest of the run.
        private static readonly ConcurrentQueue<Exception> uiErrors = new ConcurrentQueue<Exception>();
        private static bool handlerInstalled;

        // Known app bug (reported, see FocusTests): FocusWindow.SetFocus is async void and awaits the WebView2
        // between two 200 ms delays, so closing the window mid-sequence throws there, possibly during a later test.
        public const string FocusCloseBug = "FocusWindow.<SetFocus>";

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e) => uiErrors.Enqueue(e.Exception);

        public static void CatchUiErrors()
        {
            UiThread.Invoke(() =>
            {
                if (!handlerInstalled)
                    Application.ThreadException += OnThreadException;
                handlerInstalled = true;
            });
            TakeUiErrors();
        }

        // What reached the UI thread's handler since the last call, without the known Focus close bug unless asked.
        public static string[] TakeUiErrors(bool includeFocusCloseBug = false)
        {
            List<string> errors = new List<string>();
            while (uiErrors.TryDequeue(out Exception e))
            {
                if (includeFocusCloseBug || e.StackTrace == null || !e.StackTrace.Contains(FocusCloseBug))
                    errors.Add(e.GetType().Name + ": " + e.Message + " in " + (e.StackTrace ?? "").Split('\n')
                        .Select(x => x.Trim()).FirstOrDefault(x => x.Contains("Retro_Achievement_Tracker.") && !x.Contains(".Tests.")));
            }
            return errors.ToArray();
        }

        // ---- Helpers ---------------------------------------------------------------------------------------------

        public static string Css(string hex)
        {
            Color color = ColorTranslator.FromHtml(hex);
            return "rgb(" + color.R + ", " + color.G + ", " + color.B + ")";
        }

        // An installed font family other than `current`, so a setter visibly changes something.
        public static FontFamily OtherFont(FontFamily current)
        {
            FontFamily[] families = FontFamily.Families;
            return families.FirstOrDefault(x => x.Name == "Arial" && x.Name != current.Name)
                ?? families.FirstOrDefault(x => x.Name == "Courier New" && x.Name != current.Name)
                ?? families.First(x => x.Name != current.Name && x.Name.All(c => char.IsLetter(c) || c == ' '));
        }

        // CSS font-family as Chromium reports it, without the quotes it adds around names with spaces.
        public static string FontName(string cssFontFamily) => cssFontFamily?.Replace("\"", "").Replace("'", "");
    }

    // JavaScript expressions over the page's DOM. Selectors are passed as JSON strings.
    internal static class Js
    {
        private static string S(string selector) => JsonConvert.SerializeObject(selector);

        public static string Text(string selector) =>
            "(function(){var e=document.querySelector(" + S(selector) + ");return e?e.textContent:null;})()";

        public static string Style(string selector, string property) =>
            "(function(){var e=document.querySelector(" + S(selector) + ");return e?e.style[" + S(property) + "]:null;})()";

        public static string Attribute(string selector, string attribute) =>
            "(function(){var e=document.querySelector(" + S(selector) + ");return e?e.getAttribute(" + S(attribute) + "):null;})()";

        public static string Exists(string selector) => "document.querySelector(" + S(selector) + ")!==null";

        // Rendered: present, not display:none, not faded to nothing.
        public static string Displayed(string selector) =>
            "(function(){var e=document.querySelector(" + S(selector) + ");if(!e)return false;var s=getComputedStyle(e);return s.display!=='none'&&s.visibility!=='hidden'&&parseFloat(s.opacity)>0.99;})()";

        public static string Hidden(string selector) =>
            "(function(){var e=document.querySelector(" + S(selector) + ");return !!e&&getComputedStyle(e).display==='none';})()";

        // One value per matching element.
        public static string All(string selector, string valueOfE) =>
            "Array.prototype.map.call(document.querySelectorAll(" + S(selector) + "),function(e){return " + valueOfE + ";})";

        public static string AllTexts(string selector) => All(selector, "e.textContent");

        public static string AllStyles(string selector, string property) => All(selector, "e.style[" + S(property) + "]");

        public const string BodyBackground = "document.body.style.backgroundColor";
    }
}
