using DockSleep.Core;
using System;
using System.Windows.Forms;

namespace DockSleep
{
    /// <summary>Runs callbacks on the UI thread, so the controller never needs locking.</summary>
    internal sealed class WinFormsScheduler : IScheduler
    {
        public DateTime UtcNow => DateTime.UtcNow;

        public IDisposable Schedule(TimeSpan delay, Action action)
        {
            var timer = new Timer { Interval = (int)Math.Clamp(delay.TotalMilliseconds, 1, int.MaxValue) };
            var handle = new Handle(timer);
            timer.Tick += (s, e) =>
            {
                if (handle.Cancelled) { return; }
                handle.Dispose();
                action();
            };
            timer.Start();
            return handle;
        }

        sealed class Handle : IDisposable
        {
            Timer _timer;
            public Handle(Timer timer) => _timer = timer;
            public bool Cancelled => _timer == null;

            public void Dispose()
            {
                _timer?.Stop();
                _timer?.Dispose();
                _timer = null;
            }
        }
    }
}
