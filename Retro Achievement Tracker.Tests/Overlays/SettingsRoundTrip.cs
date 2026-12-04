using Retro_Achievement_Tracker.Properties;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Drawing;
using System.Linq;
using System.Reflection;

namespace Retro_Achievement_Tracker.Tests.Overlays
{
    // A controller's settings properties: each stores what it is given in one setting of its own, and reads the
    // default again after a reset.
    internal static class SettingsRoundTrip
    {
        public static IEnumerable<PropertyInfo> Properties(Type controller, params string[] except)
        {
            return controller.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetSetMethod() != null && !except.Contains(p.Name))
                .Where(p => p.PropertyType == typeof(string) || p.PropertyType == typeof(int) || p.PropertyType == typeof(bool)
                    || p.PropertyType == typeof(FontFamily) || p.PropertyType.IsEnum);
        }

        // One line per problem; empty when every property round-trips. Runs on the UI thread: some setters push
        // the value to the (closed) window.
        public static List<string> Check(Func<object> controller, params string[] except)
        {
            return UiThread.Invoke(() =>
            {
                object target = controller();
                List<string> problems = new List<string>();
                List<PropertyInfo> properties = Properties(target.GetType(), except).ToList();
                if (properties.Count == 0)
                    problems.Add("no settings properties found");

                foreach (PropertyInfo property in properties)
                {
                    TestEnvironment.ResetSettings();
                    object initial = property.GetValue(target);
                    Dictionary<string, object> before = Snapshot();

                    object value = Different(property.PropertyType, initial);
                    property.SetValue(target, value);

                    object read = property.GetValue(target);
                    if (!Same(read, value))
                        problems.Add(property.Name + ": set " + Show(value) + ", read back " + Show(read));

                    string[] written = Changed(before);
                    if (written.Length == 0)
                        problems.Add(property.Name + ": wrote no setting");

                    TestEnvironment.ResetSettings();
                    object reset = property.GetValue(target);
                    if (!Same(reset, initial))
                        problems.Add(property.Name + ": after reset " + Show(reset) + ", default " + Show(initial));
                }
                TestEnvironment.ResetSettings();
                return problems;
            });
        }

        // The settings keys a property writes.
        public static string[] KeysWrittenBy(Func<object> controller, string propertyName)
        {
            return UiThread.Invoke(() =>
            {
                object target = controller();
                PropertyInfo property = target.GetType().GetProperty(propertyName);
                TestEnvironment.ResetSettings();
                Dictionary<string, object> before = Snapshot();
                property.SetValue(target, Different(property.PropertyType, property.GetValue(target)));
                string[] written = Changed(before);
                TestEnvironment.ResetSettings();
                return written;
            });
        }

        private static Dictionary<string, object> Snapshot()
        {
            return Settings.Default.Properties.Cast<SettingsProperty>().ToDictionary(x => x.Name, x => Settings.Default[x.Name]);
        }

        private static string[] Changed(Dictionary<string, object> before)
        {
            return before.Where(x => !Equals(Settings.Default[x.Key], x.Value)).Select(x => x.Key).OrderBy(x => x).ToArray();
        }

        public static object Different(Type type, object current)
        {
            if (type == typeof(string))
                return "round-trip " + Guid.NewGuid().ToString("N").Substring(0, 6);
            if (type == typeof(int))
                return (int)current + 7;
            if (type == typeof(bool))
                return !(bool)current;
            if (type == typeof(FontFamily))
                return Overlay.OtherFont((FontFamily)current);

            // The next enum value; "None" values are not settable choices.
            Array values = Enum.GetValues(type);
            int index = Array.IndexOf(values, current);
            for (int i = 1; i <= values.Length; i++)
            {
                object next = values.GetValue((index + i) % values.Length);
                if (next.ToString() != "None")
                    return next;
            }
            throw new InvalidOperationException("no other value for " + type.Name);
        }

        private static bool Same(object a, object b)
        {
            if (a is FontFamily fa && b is FontFamily fb)
                return fa.Name == fb.Name;
            return Equals(a, b);
        }

        private static string Show(object value) => value is FontFamily f ? "font " + f.Name : "\"" + value + "\"";
    }
}
