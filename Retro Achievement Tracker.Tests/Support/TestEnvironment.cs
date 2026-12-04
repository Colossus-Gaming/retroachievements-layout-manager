using NUnit.Framework;
using Retro_Achievement_Tracker.Properties;
using System;
using System.Collections.Specialized;
using System.Configuration;
using System.IO;

namespace Retro_Achievement_Tracker.Tests
{
    // Runs once around the whole test assembly: settings live in memory (nothing reaches user.config), and files
    // the app writes relative to the working directory (stream labels, game progress) land in a temp folder.
    // In the root namespace on purpose: NUnit runs a SetUpFixture only around the tests of its own namespace.
    [SetUpFixture]
    public class TestEnvironment
    {
        public static string WorkDir { get; private set; }

        private string previousDirectory;

        [OneTimeSetUp]
        public void SetUp()
        {
            DeleteEarlierRuns();
            WorkDir = Path.Combine(Path.GetTempPath(), "rat-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(WorkDir);
            foreach (string folder in new[] { "stream-labels/user-info", "stream-labels/game-info", "stream-labels/last-five", "stream-labels/focus", "stream-labels/alerts", "game-progress" })
                Directory.CreateDirectory(Path.Combine(WorkDir, folder));

            previousDirectory = Environment.CurrentDirectory;
            Environment.CurrentDirectory = WorkDir;

            // WebView2 would otherwise put its profile next to the test host's exe.
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(WorkDir, "webview2"));

            MemorySettingsProvider provider = new MemorySettingsProvider();
            provider.Initialize(MemorySettingsProvider.ProviderName, new NameValueCollection());
            Settings.Default.Providers.Clear();
            Settings.Default.Providers.Add(provider);
            foreach (SettingsProperty property in Settings.Default.Properties)
                property.Provider = provider;
            Settings.Default.Reload();
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            Environment.CurrentDirectory = previousDirectory;
            try
            {
                Directory.Delete(WorkDir, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The warm-up WebView2 keeps its profile open to the end, so each run leaves its folder half deleted: the next
        // run clears it. Renaming fails while a folder is in use (a running test host's working directory, or a file in
        // it open), so a run in progress keeps its own.
        private static void DeleteEarlierRuns()
        {
            foreach (string folder in Directory.GetDirectories(Path.GetTempPath(), "rat-tests-*"))
            {
                try
                {
                    string doomed = Path.Combine(Path.GetTempPath(), "rat-tests-old-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.Move(folder, doomed);
                    Directory.Delete(doomed, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        // Every setting back to its default.
        public static void ResetSettings() => Settings.Default.Reload();
    }

    // Settings that only live in memory: Reload gives the defaults back, Save keeps nothing.
    public class MemorySettingsProvider : SettingsProvider
    {
        public const string ProviderName = "MemorySettingsProvider";

        public override string ApplicationName { get; set; } = "Retro Achievement Tracker tests";

        public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection collection)
        {
            SettingsPropertyValueCollection values = new SettingsPropertyValueCollection();
            foreach (SettingsProperty property in collection)
                values.Add(new SettingsPropertyValue(property) { IsDirty = false, SerializedValue = property.DefaultValue });
            return values;
        }

        public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection collection) { }
    }
}
