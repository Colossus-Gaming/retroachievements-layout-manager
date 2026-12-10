using Newtonsoft.Json;
using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using Retro_Achievement_Tracker.Properties;
using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Forms
{
    public partial class RichPresenceWindow : Form
    {
        public RichPresenceWindow()
        {
            InitializeComponent();
        }
        private void NavigationCompleted(object sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
        {
            RichPresenceController.Instance.IsOpen = true;
            RichPresenceController.Instance.UpdateRichPresence();
        }
        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);

            await InitializeAsync();
        }
        private async Task InitializeAsync()
        {
            var options = new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions();
            options.AdditionalBrowserArguments =
                "--no-sandbox --use-gl=angle --use-angle=swiftshader --enable-unsafe-swiftshader --disable-gpu-sandbox";

            var environment = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(
                null, null, options);

            await webView21.EnsureCoreWebView2Async(environment);

            webView21.NavigateToString(Resources.rich_presence_window);
        }
        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);

            RichPresenceController.Instance.IsOpen = false;
        }
        public void AssignJavaScriptVariables()
        {
            webView21.ExecuteScriptAsync("assignJavaScriptVariables();");
        }
        public void SetWindowBackgroundColor(string value, bool transparent)
        {
            MediaHelper.SetWindowBackground(this, webView21, value, transparent);
        }
        public void SetFontFamily(FontFamily value)
        {
            int lineSpacing = value.GetLineSpacing(FontStyle.Regular) / value.GetEmHeight(FontStyle.Regular);

            webView21.ExecuteScriptAsync(string.Format("setFontFamily(\"{0}\", \"{1}\");", value.Name.Replace(":", "\\:"), (lineSpacing == 0 ? 1 : lineSpacing).ToString()));
        }
        public void SetFontColor(string value)
        {
            webView21.ExecuteScriptAsync(string.Format("setFontColor(\"{0}\");", value));
        }
        public void SetMessage(string value)
        {
            // Rich Presence is free text written by set developers: encode it as a JS string literal.
            webView21.ExecuteScriptAsync("setMessage(" + JsonConvert.SerializeObject(value) + ");");
        }
        public void SetClientSize()
        {
            Invoke(new Action(() =>
            {
                ClientSize = new Size(800, 100);
            }));
        }
    }
}
