using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker.Tests.Support
{
    // One STA thread with a running message loop, shared by every test that touches WinForms or WebView2: the
    // overlay windows and WebView2 only work on such a thread, and the app's singletons create their windows on it.
    public static class UiThread
    {
        private static readonly object gate = new object();
        private static SynchronizationContext context;

        private static SynchronizationContext Context
        {
            get
            {
                lock (gate)
                {
                    if (context != null)
                        return context;

                    ManualResetEventSlim ready = new ManualResetEventSlim();
                    Thread thread = new Thread(() =>
                    {
                        context = new WindowsFormsSynchronizationContext();
                        SynchronizationContext.SetSynchronizationContext(context);
                        ready.Set();
                        Application.Run();
                    })
                    {
                        IsBackground = true,
                        Name = "Test UI thread"
                    };
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    ready.Wait();
                    return context;
                }
            }
        }

        public static T Run<T>(Func<Task<T>> action, int timeoutSeconds = 60)
        {
            TaskCompletionSource<T> result = new TaskCompletionSource<T>();

            Context.Post(async _ =>
            {
                try
                {
                    result.SetResult(await action());
                }
                catch (Exception e)
                {
                    result.SetException(e);
                }
            }, null);

            if (!result.Task.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
                throw new TimeoutException("UI thread work did not finish in " + timeoutSeconds + " s.");
            return result.Task.Result;
        }

        public static void Run(Func<Task> action, int timeoutSeconds = 60) => Run(async () => { await action(); return true; }, timeoutSeconds);

        public static T Invoke<T>(Func<T> action) => Run(() => Task.FromResult(action()));

        public static void Invoke(Action action) => Invoke(() => { action(); return true; });

        // Lets the message loop run (WebView2 navigation, timers) until `condition` holds or the time is up.
        public static async Task<bool> WaitFor(Func<bool> condition, int timeoutMs = 15000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                    return false;
                await Task.Delay(50);
            }
            return true;
        }
    }
}
