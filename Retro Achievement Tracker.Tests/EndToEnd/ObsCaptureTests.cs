using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Retro_Achievement_Tracker.Tests.Support;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Retro_Achievement_Tracker.Tests.EndToEnd
{
    // What a streamer sees: the Game Info window in an OBS Window Capture over a green backdrop, Transparent on and off.
    // Only the "Windows 10 (1903 and up)" method sees the page at all: BitBlt, which Automatic picks for these windows,
    // captures a plain rectangle (WebView2 draws outside GDI). The README tells users so.
    // Explicit: it needs an OBS (obs-websocket 5) at RAT_OBS_URL with RAT_OBS_PASSWORD; deliberately not OBS_WEBSOCKET_URL,
    // which can name a shared recorder. A window capture only draws while its scene is on air, so the test switches the
    // program scene to its own for a few seconds: it skips an OBS that is streaming, recording or sending the virtual
    // camera (or won't say), puts the old scene back and removes its own.
    // Screenshots go to RAT_OBS_OUT (default: the test work folder).
    [TestFixture, Explicit("Needs an OBS to add a scene to"), Category("Obs"), NonParallelizable]
    public class ObsCaptureTests
    {
        private const int WindowsGraphicsCapture = 2;

        [Test]
        public async Task TransparentBackground_ShowsTheSceneBehindIt_InAWindowCapture()
        {
            string url = Environment.GetEnvironmentVariable("RAT_OBS_URL");
            if (string.IsNullOrEmpty(url))
                Assert.Ignore("Set RAT_OBS_URL (and RAT_OBS_PASSWORD) to an OBS this test may add a scene to.");
            string outDir = Environment.GetEnvironmentVariable("RAT_OBS_OUT") ?? TestContext.CurrentContext.WorkDirectory;
            string scene = "RAT capture " + Guid.NewGuid().ToString("N").Substring(0, 6);
            string capture = scene + " window";

            using (FakeRa ra = new FakeRa())
            using (Obs obs = await Obs.Connect(url, Environment.GetEnvironmentVariable("RAT_OBS_PASSWORD")))
            {
                ra.AddGame(228, "Super Mario World", 4);
                using (AppSession app = AppSession.Launch(ra))
                {
                    app.Start();
                    app.SelectTab("Game Info");
                    app.Click("gameInfoOpenWindowButton");
                    app.WaitForWindow("GameInfoWindow");

                    // OBS names a window by title, class and exe, the same for every tracker.
                    if (app.Automation.GetDesktop().FindAllChildren(cf => cf.ByName("RA Tracker - Game Info")).Any(x => x.Properties.ProcessId.Value != app.Process.Id))
                        Assert.Ignore("Another tracker has a Game Info window open, and OBS can't tell the two apart.");

                    // Last thing before the switch, and failing closed: an output OBS won't report on may be live. Only
                    // the replay buffer may be missing (it needs setting up), and then it isn't running.
                    foreach (string output in new[] { "GetStreamStatus", "GetRecordStatus", "GetVirtualCamStatus", "GetReplayBufferStatus" })
                    {
                        JObject status = await obs.TryCall(output, new { });
                        if (status == null && output == "GetReplayBufferStatus")
                            continue;
                        if ((bool?)status?["outputActive"] != false)
                            Assert.Ignore("That OBS is live or won't say (" + output + "), so the test won't switch its scene.");
                    }
                    JObject program = await obs.Call("GetCurrentProgramScene", new { });
                    string previous = (string)(program["sceneName"] ?? program["currentProgramSceneName"]);

                    await obs.Call("CreateScene", new { sceneName = scene });
                    try
                    {
                        await obs.Call("SetCurrentProgramScene", new { sceneName = scene });
                        await obs.Call("CreateInput", new
                        {
                            sceneName = scene, inputName = scene + " backdrop", inputKind = "color_source_v3",
                            inputSettings = new { color = 0xFF00FF00u, width = 1920, height = 1080 }   // ABGR: green
                        });
                        await obs.Call("CreateInput", new { sceneName = scene, inputName = capture, inputKind = "window_capture", inputSettings = new { method = WindowsGraphicsCapture, cursor = false } });
                        await obs.Call("SetInputSettings", new { inputName = capture, inputSettings = new { window = await FindWindow(obs, capture, "RA Tracker - Game Info"), priority = 0 } });

                        Shot transparent = await Capture(app, obs, scene, capture, true, outDir);
                        Assert.That(transparent.SeeThrough, Is.GreaterThan(0.5), "most of the window shows the scene behind it");
                        Assert.That(transparent.KeyColour, Is.Zero, "no #010001 left over from the colour key");
                        Assert.That(transparent.Edges, Is.LessThan(0.001), "no line along the window's edges or in its corners (the frame's outline)");

                        Shot opaque = await Capture(app, obs, scene, capture, false, outDir);
                        Assert.That(opaque.SeeThrough, Is.LessThan(0.01), "the background colour is captured as is");
                    }
                    finally
                    {
                        await obs.TryCall("SetCurrentProgramScene", new { sceneName = previous });
                        await obs.TryCall("RemoveScene", new { sceneName = scene });
                        await obs.TryCall("RemoveInput", new { inputName = scene + " backdrop" });
                        await obs.TryCall("RemoveInput", new { inputName = capture });
                    }
                }
            }
        }

        // OBS's window list catches up with a new window after a moment.
        private static async Task<string> FindWindow(Obs obs, string capture, string title)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (true)
            {
                JObject list = await obs.Call("GetInputPropertiesListPropertyItems", new { inputName = capture, propertyName = "window" });
                string window = list["propertyItems"].Select(x => (string)x["itemValue"]).FirstOrDefault(x => x != null && x.StartsWith(title + ":"));
                if (window != null)
                    return window;
                if (DateTime.UtcNow > deadline)
                    Assert.Fail("OBS doesn't list " + title + ": " + string.Join(" | ", list["propertyItems"].Select(x => (string)x["itemName"])));
                Thread.Sleep(500);
            }
        }

        private class Shot
        {
            public double SeeThrough, KeyColour, Edges;
        }

        // The capture's own pixels, alpha kept, plus the scene for a person to look at.
        private static async Task<Shot> Capture(AppSession app, Obs obs, string scene, string capture, bool transparent, string outDir)
        {
            app.Toggle("gameInfoBackgroundTransparentCheckBox", transparent);
            Thread.Sleep(1500);
            string name = transparent ? "transparent" : "opaque";
            await Screenshot(obs, scene, Path.Combine(outDir, "obs-scene-" + name + ".png"));
            using (Bitmap image = await Screenshot(obs, capture, Path.Combine(outDir, "obs-window-" + name + ".png")))
            {
                int clear = 0, key = 0, edges = 0, edgeLines = 0;
                for (int y = 0; y < image.Height; y++)
                    for (int x = 0; x < image.Width; x++)
                    {
                        Color c = image.GetPixel(x, y);
                        if (c.A == 0) clear++;
                        else if (c.R == 1 && c.G == 0 && c.B == 1) key++;
                        if (x == 0 || x == image.Width - 1 || y == 0 || y == image.Height - 1)
                        {
                            edges++;
                            if (c.A > 0) edgeLines++;
                        }
                    }
                double total = image.Width * image.Height;
                TestContext.Progress.WriteLine("{0}: {1}x{2}, {3:P0} see-through, {4:P0} key colour, {5:P0} of the edge pixels visible",
                    name, image.Width, image.Height, clear / total, key / total, edgeLines / (double)edges);
                return new Shot { SeeThrough = clear / total, KeyColour = key / total, Edges = edgeLines / (double)edges };
            }
        }

        // A window capture has no size until its first frame arrives.
        private static async Task<Bitmap> Screenshot(Obs obs, string source, string path)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (true)
            {
                try
                {
                    JObject shot = await obs.Call("GetSourceScreenshot", new { sourceName = source, imageFormat = "png" });
                    string data = (string)shot["imageData"];
                    byte[] png = Convert.FromBase64String(data.Substring(data.IndexOf(',') + 1));
                    File.WriteAllBytes(path, png);
                    TestContext.AddTestAttachment(path);
                    return new Bitmap(new MemoryStream(png));
                }
                catch (InvalidOperationException) when (DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(500);
                }
            }
        }

        // Just enough of obs-websocket 5: identify (answering its challenge), then one request at a time.
        private sealed class Obs : IDisposable
        {
            private readonly ClientWebSocket socket = new ClientWebSocket();
            private int lastId;

            public static async Task<Obs> Connect(string url, string password)
            {
                Obs obs = new Obs();
                await obs.socket.ConnectAsync(new Uri(url), CancellationToken.None);
                JToken auth = (await obs.Receive())["d"]["authentication"];
                JObject identify = new JObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0 };
                if (auth != null)
                    identify["authentication"] = Hash(Hash((password ?? "") + (string)auth["salt"]) + (string)auth["challenge"]);
                await obs.Send(new JObject { ["op"] = 1, ["d"] = identify });
                JObject identified = await obs.Receive();
                if ((int)identified["op"] != 2)
                    throw new InvalidOperationException("OBS refused to identify: " + identified);
                return obs;
            }

            private static string Hash(string text)
            {
                using (SHA256 sha = SHA256.Create())
                    return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
            }

            public async Task<JObject> Call(string requestType, object data)
            {
                string id = (++lastId).ToString();
                await Send(new JObject { ["op"] = 6, ["d"] = new JObject { ["requestType"] = requestType, ["requestId"] = id, ["requestData"] = JObject.FromObject(data) } });
                while (true)
                {
                    JObject message = await Receive();
                    if ((int)message["op"] != 7 || (string)message["d"]["requestId"] != id)
                        continue;
                    JToken status = message["d"]["requestStatus"];
                    if (!(bool)status["result"])
                        throw new InvalidOperationException(requestType + " failed: " + status["code"] + " " + status["comment"]);
                    return message["d"]["responseData"] as JObject ?? new JObject();
                }
            }

            public async Task<JObject> TryCall(string requestType, object data)
            {
                try { return await Call(requestType, data); } catch (InvalidOperationException) { return null; }
            }

            private Task Send(JObject message)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(message.ToString(Newtonsoft.Json.Formatting.None));
                return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
            }

            private async Task<JObject> Receive()
            {
                using (MemoryStream message = new MemoryStream())
                {
                    byte[] buffer = new byte[64 * 1024];
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                        if (result.MessageType == WebSocketMessageType.Close)
                            throw new InvalidOperationException("OBS closed the connection: " + result.CloseStatus + " " + result.CloseStatusDescription);
                        message.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);
                    return JObject.Parse(Encoding.UTF8.GetString(message.ToArray()));
                }
            }

            public void Dispose() => socket.Dispose();
        }
    }
}
