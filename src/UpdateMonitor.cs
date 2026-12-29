using System;
using System.Threading;
using System.Windows.Threading;

namespace FloatDesk
{
    // Checks are read-only. Only the explicit confirmation in the help window
    // can download a release and start the replacement.
    internal sealed class UpdateMonitor
    {
        readonly Func<ReleaseInfo> fetch;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly DispatcherTimer timer = new DispatcherTimer();
        DateTime lastCheck;
        public event Action Changed;
        public ReleaseInfo Available { get; private set; }
        public bool Checking { get; private set; }
        public bool Failed { get; private set; }
        public bool Checked { get { return lastCheck != default(DateTime); } }

        public UpdateMonitor(Func<ReleaseInfo> fetch)
        {
            this.fetch = fetch;
            timer.Interval = TimeSpan.FromSeconds(10);
            timer.Tick += delegate {
                timer.Interval = TimeSpan.FromDays(1);
                Check(false);
            };
        }

        public void Start() { timer.Start(); }
        public void Stop() { timer.Stop(); }

        public void Check(bool manual)
        {
            if (Checking || (!manual && DateTime.UtcNow-lastCheck < TimeSpan.FromMinutes(15))) return;
            Checking = true;
            Notify();
            ThreadPool.QueueUserWorkItem(delegate {
                ReleaseInfo release;
                try { release = fetch(); }
                catch (Exception) { release = null; }
                dispatcher.BeginInvoke(new Action(delegate {
                    Failed = release == null;
                    if (!Failed)
                    {
                        Available = release.Number > ReleaseInfo.Current ? release : null;
                        lastCheck = DateTime.UtcNow;
                    }
                    Checking = false;
                    Notify();
                }));
            });
        }

        void Notify()
        {
            if (Changed != null) Changed();
        }
    }
}
