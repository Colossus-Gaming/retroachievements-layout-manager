using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using NUnit.Framework;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Xml;

namespace Retro_Achievement_Tracker.Tests.EndToEnd
{
    // The real app, launched against a FakeRa and driven over UI Automation. Each session gets its own working
    // directory (stream labels, game progress) and WebView2 profile. .NET keys user.config to the exe's path, so the
    // tests run the copy in their own output folder (never the app's bin\Debug, which a developer runs by hand with
    // their own settings and key), and the settings folder that copy creates is removed afterwards.
    public sealed class AppSession : IDisposable
    {
        // User-scoped settings land in %LOCALAPPDATA%\Retro_Achievement_Tracker\<exe>_Url_<hash of the exe path>.
        private static readonly string SettingsRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Retro_Achievement_Tracker");

        public readonly string WorkDir;
        public readonly Process Process;
        public readonly UIA3Automation Automation = new UIA3Automation();
        public Window Main { get; private set; }

        private readonly bool settingsRootExisted;
        private readonly HashSet<string> settingsBefore;
        // What the app wrote to its console: every exception it catches and carries on from.
        private readonly System.Text.StringBuilder console = new System.Text.StringBuilder();

        private AppSession(FakeRa ra)
        {
            WorkDir = Path.Combine(Path.GetTempPath(), "rat-e2e-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(WorkDir);

            DeleteLeftoverTestSettings();
            settingsRootExisted = Directory.Exists(SettingsRoot);
            settingsBefore = new HashSet<string>(settingsRootExisted ? Directory.GetDirectories(SettingsRoot) : new string[0], StringComparer.OrdinalIgnoreCase);

            ProcessStartInfo start = new ProcessStartInfo(ExePath)
            {
                UseShellExecute = false,
                WorkingDirectory = WorkDir
            };
            start.EnvironmentVariables["RAT_TEST_SERVER"] = ra.Url;
            start.EnvironmentVariables["RAT_POLL_SECONDS"] = "2";
            start.EnvironmentVariables["WEBVIEW2_USER_DATA_FOLDER"] = Path.Combine(WorkDir, "webview2");
            start.RedirectStandardOutput = true;
            Process = Process.Start(start);
            Process.OutputDataReceived += (sender, e) => { lock (console) console.AppendLine(e.Data); };
            Process.BeginOutputReadLine();
        }

        // Starting takes several seconds (the update check, every overlay window and its WebView2) and much longer on
        // a busy machine, so this one wait is longer than the rest.
        public static AppSession Launch(FakeRa ra)
        {
            Stopwatch watch = Stopwatch.StartNew();
            AppSession session = new AppSession(ra);
            try
            {
                session.Main = Until(() => session.TopWindows().FirstOrDefault(x => x.AutomationId == "MainWindow"), x => x != null,
                    () => "the main window (process " + (session.Process.HasExited ? "exited with " + session.Process.ExitCode : "running") + ", its windows: " + string.Join(", ", session.TopWindows().Select(x => x.AutomationId + " '" + x.Name + "'")) + ")", 60000).AsWindow();
                // OnShown has run once it disabled Stop (no credentials yet).
                Until(() => session.Find("stopButton").IsEnabled, x => !x, "the main window to finish loading");
                TestContext.Progress.WriteLine("App up in " + watch.ElapsedMilliseconds + " ms.");
                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        // The copy the build puts in the test output, with its .exe.config, images and videos.
        private static string ExePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Retro Achievement Tracker.exe");

        // ---- Finding things ------------------------------------------------------------------------------------------

        // The app's top-level windows: the main window and any overlay or dialog it opened.
        public AutomationElement[] TopWindows() => Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(Process.Id));

        public AutomationElement WaitForWindow(string automationId) => Until(() => TopWindows().FirstOrDefault(x => x.AutomationId == automationId), x => x != null, "window " + automationId);

        // Error dialogs on screen, as title and text: a message box, or WinForms' crash dialog (ThreadExceptionDialog),
        // the only form without a Name, which UIA reports as the AutomationId (every form of the app has one).
        public string[] ErrorDialogs()
        {
            return TopWindows()
                .Where(x => x.ClassName == "#32770" || x.ClassName?.StartsWith("WindowsForms10.") == true && x.ControlType == ControlType.Window && string.IsNullOrEmpty(x.AutomationId))
                .Select(x => x.Name + ": " + string.Join(" | ", x.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(t => t.Name)))
                .ToArray();
        }

        // Controls on a tab that isn't selected aren't in the tree: select it first.
        public AutomationElement Find(string automationId) => Until(() => Main.FindFirstDescendant(cf => cf.ByAutomationId(automationId)), x => x != null, automationId);

        // Null while the control is hidden (WinForms drops invisible windows from the tree) or off screen.
        public AutomationElement FindShown(string automationId)
        {
            AutomationElement element = Main.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
            return element != null && !element.Properties.IsOffscreen.ValueOrDefault ? element : null;
        }

        public string Text(string automationId) => Find(automationId).Name;

        // A control's text once it satisfies `done`.
        public string TextUntil(string automationId, Func<string, bool> done, int timeoutMs = 20000)
        {
            return Until(() => Main.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.Name, x => x != null && done(x), automationId + "'s text", timeoutMs);
        }

        public string TextUntil(string automationId, string expected) => TextUntil(automationId, x => x == expected);

        public bool IsEnabled(string automationId) => Find(automationId).IsEnabled;

        public bool IsChecked(string automationId) => Find(automationId).Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On;

        // ---- Acting --------------------------------------------------------------------------------------------------

        public void SetText(string automationId, string value) => Find(automationId).Patterns.Value.Pattern.SetValue(value);

        public void Click(string automationId)
        {
            AutomationElement button = Find(automationId);
            Until(() => button.IsEnabled, x => x, automationId + " to be enabled");
            button.Patterns.Invoke.Pattern.Invoke();
        }

        public void Toggle(string automationId, bool on)
        {
            AutomationElement box = Find(automationId);
            if (IsChecked(automationId) != on)
                box.Patterns.Toggle.Pattern.Toggle();
            Until(() => IsChecked(automationId), x => x == on, automationId + " to be " + (on ? "checked" : "unchecked"));
        }

        // Fills the credentials and presses Start.
        public void Start(string apiKey = FakeRa.ApiKey)
        {
            SetText("usernameTextBox", FakeRa.UserName);
            SetText("apiKeyTextBox", apiKey);
            Click("startButton");
            Until(() => IsEnabled("stopButton"), x => x, "Stop to be enabled");
        }

        // UIA's SelectionItem.Select on a Win32 tab sends TCM_SETCURSEL, which marks the tab without telling WinForms,
        // so the page never changes. The click a user makes, posted to the tab control's own window, does: no real
        // mouse, no focus needed, so other windows on the desktop can't get in the way.
        public void SelectTab(string name, string tabControlId = "mainTabControl")
        {
            AutomationElement control = Find(tabControlId);
            AutomationElement tab = Until(() => control.FindFirstChild(cf => cf.ByControlType(ControlType.TabItem).And(cf.ByName(name))), x => x != null, "tab " + name);
            if (!tab.Patterns.SelectionItem.Pattern.IsSelected.Value)
            {
                IntPtr hwnd = control.Properties.NativeWindowHandle.Value;
                System.Drawing.Rectangle bounds = tab.BoundingRectangle;
                Point point = new Point { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 };
                ScreenToClient(hwnd, ref point);
                IntPtr at = new IntPtr((point.Y << 16) | (point.X & 0xFFFF));
                PostMessage(hwnd, WM_LBUTTONDOWN, new IntPtr(1), at);
                PostMessage(hwnd, WM_LBUTTONUP, IntPtr.Zero, at);
            }
            Until(() => tab.Patterns.SelectionItem.Pattern.IsSelected.Value, x => x, "tab " + name + " to be selected");
        }

        // The combo box's items, as listed (reading them opens and closes the drop-down).
        public string[] Items(string comboId)
        {
            ComboBox combo = Find(comboId).AsComboBox();
            string[] items = combo.Items.Select(x => x.Name).ToArray();
            if (combo.ExpandCollapseState != ExpandCollapseState.Collapsed)
                combo.Collapse();
            return items;
        }

        public string SelectedItem(string comboId) => Find(comboId).Patterns.Value.Pattern.Value.Value;

        // Like the tabs, UIA's SelectionItem.Select (and ExpandCollapse around it) changes a Win32 combo box with
        // CB_SETCURSEL, which raises no SelectedIndexChanged. Home then Down keys, posted to the combo box's window,
        // move the selection the way a user does.
        public void SelectItem(string comboId, string item)
        {
            string[] items = Items(comboId);
            int index = Array.IndexOf(items, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), item + " is not one of " + string.Join(", ", items));

            IntPtr hwnd = Find(comboId).Properties.NativeWindowHandle.Value;
            PressKey(hwnd, VK_HOME);
            for (int i = 0; i < index; i++)
                PressKey(hwnd, VK_DOWN);
            Until(() => SelectedItem(comboId), x => x == item, comboId + " to select " + item);
        }

        private static void PressKey(IntPtr hwnd, int key)
        {
            PostMessage(hwnd, WM_KEYDOWN, new IntPtr(key), new IntPtr(1));
            PostMessage(hwnd, WM_KEYUP, new IntPtr(key), new IntPtr(unchecked((int)0xC0000001)));
        }

        private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
        private const int VK_HOME = 0x24, VK_DOWN = 0x28;

        private struct Point
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref Point point);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // ---- Files the app writes ------------------------------------------------------------------------------------

        public string ReadFile(string relativePath)
        {
            string path = Path.Combine(WorkDir, relativePath);
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        public string FileUntil(string relativePath, Func<string, bool> done, int timeoutMs = 20000)
        {
            return Until(() => ReadFile(relativePath), x => x != null && done(x), relativePath, timeoutMs);
        }

        // ---- Waiting -------------------------------------------------------------------------------------------------

        public static T Until<T>(Func<T> read, Func<T, bool> done, string what, int timeoutMs = 20000) => Until(read, done, () => what, timeoutMs);

        // Reads until `done` holds, for at most `timeoutMs`. UIA throws while windows come and go: that is retried.
        public static T Until<T>(Func<T> read, Func<T, bool> done, Func<string> what, int timeoutMs = 20000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            T last = default(T);
            Exception error = null;
            while (true)
            {
                try
                {
                    last = read();
                    if (done(last))
                        return last;
                    error = null;
                }
                catch (Exception e) when (!(e is AssertionException))
                {
                    error = e;
                }

                if (DateTime.UtcNow > deadline)
                    Assert.Fail("Timed out after " + timeoutMs + " ms waiting for " + what() + ". Last value: " + (last?.ToString() ?? "null") + (error != null ? "; last error: " + error.Message : ""));
                Thread.Sleep(150);
            }
        }

        // ---- Teardown ------------------------------------------------------------------------------------------------

        // Closes the main window as a user would; true if the process then exits by itself.
        public bool Close(int timeoutMs = 15000)
        {
            if (Process.HasExited)
                return true;
            try
            {
                Main?.Patterns.Window.Pattern.Close();
            }
            catch (Exception) { }
            return Process.WaitForExit(timeoutMs);
        }

        public void Dispose()
        {
            Stopwatch watch = Stopwatch.StartNew();
            if (!Close())
            {
                // Only the process this session started.
                try
                {
                    Process.Kill();
                    Process.WaitForExit(10000);
                }
                catch (InvalidOperationException) { }
            }
            Automation.Dispose();
            Process.Dispose();

            DeleteNewSettings();
            // WebView2's own processes outlive the app by a moment and hold the profile open.
            DeleteWithRetry(WorkDir);
            TestContext.Progress.WriteLine("App closed and cleaned up in " + watch.ElapsedMilliseconds + " ms.");
            lock (console)
            {
                if (console.ToString().Trim().Length > 0)
                    TestContext.Out.WriteLine("App console:" + Environment.NewLine + console);
            }
        }

        // A run that crashed leaves its settings behind, and saved credentials would skip the app's first-run state.
        // Only a settings folder (SettingsRoot\<exe>_Url_<hash>\<version>\user.config) whose saved key is the fake one
        // is the tests' own.
        private static void DeleteLeftoverTestSettings()
        {
            if (!Directory.Exists(SettingsRoot))
                return;

            foreach (string config in Directory.GetFiles(SettingsRoot, "user.config", SearchOption.AllDirectories))
            {
                string folder = Path.GetDirectoryName(Path.GetDirectoryName(config));
                if (string.Equals(Path.GetDirectoryName(folder), SettingsRoot, StringComparison.OrdinalIgnoreCase) && SavedKey(config) == FakeRa.ApiKey)
                    DeleteWithRetry(folder);
            }
        }

        private static string SavedKey(string config)
        {
            try
            {
                XmlDocument xml = new XmlDocument();
                xml.Load(config);
                return xml.SelectSingleNode("configuration/userSettings/Retro_Achievement_Tracker.Properties.Settings/setting[@name='ra_key']/value")?.InnerText;
            }
            catch (Exception e) when (e is XmlException || e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private void DeleteNewSettings()
        {
            if (!Directory.Exists(SettingsRoot))
                return;

            foreach (string folder in Directory.GetDirectories(SettingsRoot).Where(x => !settingsBefore.Contains(x)))
                DeleteWithRetry(folder);

            if (!settingsRootExisted && !Directory.EnumerateFileSystemEntries(SettingsRoot).Any())
                DeleteWithRetry(SettingsRoot);
        }

        private static void DeleteWithRetry(string folder)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (Directory.Exists(folder))
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (DateTime.UtcNow > deadline)
                    {
                        TestContext.Progress.WriteLine("Could not delete " + folder + ": " + e.Message);
                        return;
                    }
                    Thread.Sleep(250);
                }
            }
        }
    }
}
