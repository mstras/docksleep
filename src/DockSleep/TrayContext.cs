using DockSleep.Core;
using DockSleep.Interop;
using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DockSleep
{
    internal sealed class TrayContext : ApplicationContext
    {
        static readonly int[] DelayChoices = { 1, 2, 3, 5, 10, 15, 30 };

        /// <summary>How long to wait after asking for Modern Standby before falling back to hibernate.</summary>
        static readonly TimeSpan StandbyFallbackDelay = TimeSpan.FromMinutes(3);

        readonly AppSettings _settings;
        readonly WinFormsScheduler _scheduler = new WinFormsScheduler();
        readonly SleepController _controller;
        readonly PowerPlanManager _plan;
        readonly PowerEventWindow _events;
        readonly NotifyIcon _tray;
        readonly Timer _dockDebounce = new Timer { Interval = 2500 };
        readonly Timer _dockPoll = new Timer { Interval = 30_000 };
        readonly Timer _uiTick = new Timer { Interval = 1000 };

        ToolStripMenuItem _statusItem, _countdownItem, _delayMenu, _detectionMenu, _methodMenu, _startupItem, _fallbackItem, _hibernateTimerItem;
        IDisposable _standbyFallback;
        bool _sleepInProgress, _shutDown;
        Icon _icon;
        string _iconKey;

        public TrayContext()
        {
            _settings = AppSettings.Load();
            _controller = new SleepController(_scheduler, TimeSpan.FromMinutes(_settings.DelayMinutes));
            _plan = new PowerPlanManager(_settings);

            _tray = new NotifyIcon { Text = "DockSleep", ContextMenuStrip = buildMenu() };
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) { showMenu(); } };
            _tray.Visible = true;

            _controller.StateChanged += onStateChanged;
            _controller.SleepRequested += onSleepRequested;

            _dockDebounce.Tick += (s, e) => { _dockDebounce.Stop(); checkDock("debounced change"); };
            _dockPoll.Tick += (s, e) => checkDock(null);
            _uiTick.Tick += (s, e) => updateUi();

            _events = new PowerEventWindow();
            _events.LidChanged += open =>
            {
                Log.Write($"Lid {(open ? "opened" : "closed")}");
                if (open) { cancelStandbyFallback(); }
                _controller.SetLidOpen(open);
            };
            _events.AcPowerChanged += onAc => { Log.Write($"Power source: {(onAc ? "AC" : "battery")}"); scheduleDockCheck(); };
            _events.DisplaysOrDevicesChanged += scheduleDockCheck;
            _events.ActivePlanChanged += _ => safely("plan change", () => _plan.OnActiveSchemeChanged(_controller.DesiredLidPolicy));
            _events.ConsoleDisplayChanged += on => { if (on) { cancelStandbyFallback(); } };
            _events.Suspending += () => { Log.Write("System suspending"); cancelStandbyFallback(); _controller.OnSuspending(); };
            _events.Resumed += () => { Log.Write("System resumed"); _controller.OnResumed(); scheduleDockCheck(); };

            SystemEvents.SessionEnded += (s, e) => shutdown("session ended");

            Log.Write($"DockSleep started. Delay={_settings.DelayMinutes} min, detection={_settings.DockDetection}, " +
                      $"method={_settings.SleepMethod}, {SleepExecutor.GetCapabilities()}");

            safely("hibernate timer", () => _plan.ApplyHibernateOverride());
            checkDock("startup");
            _events.Register();
            _dockPoll.Start();
            updateUi();
        }

        // ------------------------------------------------------------------ state

        void scheduleDockCheck()
        {
            // Docks bring displays/USB up and down in bursts; act once things settle.
            _dockDebounce.Stop();
            _dockDebounce.Start();
        }

        void checkDock(string reason)
        {
            safely("dock check", () =>
            {
                int external = DockDetector.CountExternalDisplays(out var displays);
                bool onAc = DockDetector.IsOnAcPower();
                bool docked = DockRule.IsDocked(_settings.DockDetection, external > 0, onAc);

                if (reason != null || _controller.Docked != docked)
                {
                    Log.Write($"Dock check ({reason ?? "poll"}): docked={docked}, external displays={external}, AC={onAc}; [{displays}]");
                }
                _controller.SetDocked(docked);
            });
        }

        void onStateChanged()
        {
            safely("lid policy", () => _plan.ApplyLid(_controller.DesiredLidPolicy));

            if (_controller.CountdownActive && !_uiTick.Enabled)
            {
                Log.Write($"Undocked with lid closed: sleeping in {_controller.Delay.TotalMinutes:0.#} min unless docked or opened");
            }
            _uiTick.Enabled = _controller.CountdownActive;
            updateUi();
        }

        void onSleepRequested()
        {
            if (_sleepInProgress) { return; }
            _sleepInProgress = true;
            var method = _settings.SleepMethod;
            var hwnd = _events.Handle;

            // SetSuspendState blocks until wake; keep the UI thread free to answer suspend notifications.
            Task.Run(() => SleepExecutor.Sleep(method, hwnd)).ContinueWith(t =>
            {
                _sleepInProgress = false;
                var outcome = t.IsFaulted ? SleepOutcome.Failed : t.Result;
                if (t.IsFaulted) { Log.Write($"Sleep threw: {t.Exception?.GetBaseException()}"); }
                Log.Write($"Sleep outcome: {outcome}");

                if (outcome == SleepOutcome.StandbyRequested) { armStandbyFallback(); }
                else if (outcome == SleepOutcome.Failed)
                {
                    _tray.ShowBalloonTip(5000, "DockSleep", "Couldn't put the PC to sleep. Try a different Sleep method from the tray menu.", ToolTipIcon.Warning);
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Modern Standby can be blocked by apps/drivers; if we're still awake and still undocked+shut, hibernate.</summary>
        void armStandbyFallback()
        {
            cancelStandbyFallback();
            if (!_settings.HibernateFallback)
            {
                Log.Write("Modern Standby requested; hibernate fallback is off, so docking can still wake the laptop");
                return;
            }
            if (!SleepExecutor.GetCapabilities().Hibernate)
            {
                Log.Write("Hibernate fallback is on, but hibernate isn't enabled on this PC (powercfg /hibernate on)");
                return;
            }

            _standbyFallback = _scheduler.Schedule(StandbyFallbackDelay, () =>
            {
                _standbyFallback = null;
                if (_controller.ShouldSleep && !_sleepInProgress)
                {
                    Log.Write("Still awake after Modern Standby request; hibernating instead");
                    _sleepInProgress = true;
                    var hwnd = _events.Handle;
                    Task.Run(() => SleepExecutor.Sleep(SleepMethod.Hibernate, hwnd))
                        .ContinueWith(_ => _sleepInProgress = false, TaskScheduler.FromCurrentSynchronizationContext());
                }
            });
        }

        void cancelStandbyFallback()
        {
            _standbyFallback?.Dispose();
            _standbyFallback = null;
        }

        // ------------------------------------------------------------------ UI

        ContextMenuStrip buildMenu()
        {
            var menu = new ContextMenuStrip();

            _statusItem = new ToolStripMenuItem("Starting…") { Enabled = false };
            _countdownItem = new ToolStripMenuItem("") { Enabled = false, Visible = false };
            menu.Items.Add(_statusItem);
            menu.Items.Add(_countdownItem);
            menu.Items.Add(new ToolStripSeparator());

            _delayMenu = new ToolStripMenuItem("Sleep after undocking with lid closed");
            foreach (var minutes in DelayChoices)
            {
                var item = new ToolStripMenuItem(minutes == 1 ? "1 minute" : $"{minutes} minutes") { Tag = minutes };
                item.Click += (s, e) =>
                {
                    _settings.DelayMinutes = minutes;
                    _settings.Save();
                    _controller.Delay = TimeSpan.FromMinutes(minutes);
                    Log.Write($"Delay set to {minutes} min");
                };
                _delayMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(_delayMenu);

            _detectionMenu = new ToolStripMenuItem("Count as docked when");
            addEnumChoice(_detectionMenu, "An external monitor is connected", DockDetection.ExternalDisplay);
            addEnumChoice(_detectionMenu, "Plugged into power", DockDetection.AcPower);
            addEnumChoice(_detectionMenu, "External monitor or power", DockDetection.ExternalDisplayOrAc);
            addEnumChoice(_detectionMenu, "External monitor and power", DockDetection.ExternalDisplayAndAc);
            menu.Items.Add(_detectionMenu);

            _methodMenu = new ToolStripMenuItem("Sleep method");
            addEnumChoice(_methodMenu, "Automatic (recommended)", SleepMethod.Auto);
            addEnumChoice(_methodMenu, "Sleep", SleepMethod.Sleep);
            addEnumChoice(_methodMenu, "Hibernate", SleepMethod.Hibernate);
            _methodMenu.DropDownItems.Add(new ToolStripSeparator());
            _fallbackItem = new ToolStripMenuItem("Hibernate if standby doesn't start within 3 min (docking won't wake it)");
            _fallbackItem.Click += (s, e) =>
            {
                _settings.HibernateFallback = !_settings.HibernateFallback;
                _settings.Save();
                if (!_settings.HibernateFallback) { cancelStandbyFallback(); }
                Log.Write($"Setting changed: HibernateFallback={_settings.HibernateFallback}");
            };
            _methodMenu.DropDownItems.Add(_fallbackItem);
            _hibernateTimerItem = new ToolStripMenuItem("Never auto-hibernate while asleep (keeps dock-to-wake working)");
            _hibernateTimerItem.Click += (s, e) =>
            {
                _settings.DisableHibernateTimer = !_settings.DisableHibernateTimer;
                _settings.Save();
                Log.Write($"Setting changed: DisableHibernateTimer={_settings.DisableHibernateTimer}");
                safely("hibernate timer", () => _plan.ApplyHibernateOverride());
            };
            _methodMenu.DropDownItems.Add(_hibernateTimerItem);
            menu.Items.Add(_methodMenu);

            _startupItem = new ToolStripMenuItem("Start with Windows");
            _startupItem.Click += (s, e) => safely("startup toggle", () => StartupRegistration.Set(!StartupRegistration.IsEnabled));
            menu.Items.Add(_startupItem);

            menu.Items.Add(new ToolStripSeparator());

            var details = new ToolStripMenuItem("Status details…");
            details.Click += (s, e) => showDetails();
            menu.Items.Add(details);

            var sleepNow = new ToolStripMenuItem("Test: sleep now");
            sleepNow.Click += (s, e) => onSleepRequested();
            menu.Items.Add(sleepNow);

            var openLog = new ToolStripMenuItem("Open log");
            openLog.Click += (s, e) => safely("open log", () =>
            {
                Log.Write("Log opened");
                Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
            });
            menu.Items.Add(openLog);

            menu.Items.Add(new ToolStripSeparator());

            var exit = new ToolStripMenuItem("Exit (restores your lid setting)");
            exit.Click += (s, e) => { shutdown("exit"); ExitThread(); };
            menu.Items.Add(exit);

            menu.Opening += (s, e) => refreshMenuChecks();
            return menu;
        }

        void addEnumChoice<T>(ToolStripMenuItem parent, string text, T value) where T : struct, Enum
        {
            var item = new ToolStripMenuItem(text) { Tag = value };
            item.Click += (s, e) =>
            {
                if (value is DockDetection d) { _settings.DockDetection = d; }
                if (value is SleepMethod m) { _settings.SleepMethod = m; }
                _settings.Save();
                Log.Write($"Setting changed: {typeof(T).Name}={value}");
                checkDock("setting changed");
            };
            parent.DropDownItems.Add(item);
        }

        void refreshMenuChecks()
        {
            foreach (ToolStripMenuItem i in _delayMenu.DropDownItems) { i.Checked = (int)i.Tag == _settings.DelayMinutes; }
            foreach (ToolStripMenuItem i in _detectionMenu.DropDownItems) { i.Checked = (DockDetection)i.Tag == _settings.DockDetection; }
            foreach (var i in _methodMenu.DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Tag is SleepMethod))
            {
                i.Checked = (SleepMethod)i.Tag == _settings.SleepMethod;
            }
            _fallbackItem.Checked = _settings.HibernateFallback;
            _hibernateTimerItem.Checked = _settings.DisableHibernateTimer;
            try { _startupItem.Checked = StartupRegistration.IsEnabled; } catch { _startupItem.Checked = false; }
            updateUi();
        }

        void showMenu()
        {
            // NotifyIcon only opens its menu on right-click; this is the standard way to open it on left-click too.
            typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_tray, null);
        }

        void updateUi()
        {
            if (_shutDown) { return; }

            string dock = _controller.Docked switch { true => "Docked", false => "Undocked", _ => "Checking dock…" };
            string lid = _controller.LidOpen switch { true => "lid open", false => "lid closed", _ => "lid unknown" };
            _statusItem.Text = $"{dock} · {lid}";

            string tip;
            if (_controller.SleepDueUtc is DateTime due)
            {
                var left = due - DateTime.UtcNow;
                if (left < TimeSpan.Zero) { left = TimeSpan.Zero; }
                var countdown = $"Sleeping in {(int)left.TotalMinutes}:{left.Seconds:00}";
                _countdownItem.Text = countdown;
                _countdownItem.Visible = true;
                tip = $"DockSleep – {countdown}";
                setIcon("countdown", Color.FromArgb(245, 158, 11));
            }
            else
            {
                _countdownItem.Visible = false;
                tip = $"DockSleep – {dock}, {lid}";
                if (_controller.Docked == true) { setIcon("docked", Color.FromArgb(59, 130, 246)); }
                else { setIcon("idle", Color.FromArgb(156, 163, 175)); }
            }

            _tray.Text = tip.Length > 127 ? tip.Substring(0, 127) : tip;
        }

        void setIcon(string key, Color color)
        {
            if (key == _iconKey) { return; }
            var old = _icon;
            _icon = drawLaptop(color);
            _iconKey = key;
            _tray.Icon = _icon;
            old?.Dispose();
        }

        static Icon drawLaptop(Color color)
        {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            float u = size / 16f;

            using var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var fill = new SolidBrush(color);
                using var screen = new SolidBrush(Color.FromArgb(40, 40, 40));
                g.FillRectangle(fill, 2 * u, 2 * u, 12 * u, 9 * u);         // lid
                g.FillRectangle(screen, 3.5f * u, 3.5f * u, 9 * u, 6 * u);  // screen
                g.FillRectangle(fill, 0, 11.5f * u, 16 * u, 2.5f * u);      // base
            }

            var hIcon = bmp.GetHicon();
            try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
            finally { Native.DestroyIcon(hIcon); }
        }

        void showDetails()
        {
            string text;
            try
            {
                int external = DockDetector.CountExternalDisplays(out var displays);
                var plan = PowerPlanManager.GetActiveScheme();
                var (ac, dc) = PowerPlanManager.ReadLidAction(plan);
                var (hAc, hDc) = PowerPlanManager.ReadHibernateAfter(plan);
                text =
                    $"Docked: {_controller.Docked}\n" +
                    $"Lid open: {_controller.LidOpen}\n" +
                    $"External displays: {external}  [{displays}]\n" +
                    $"On AC power: {DockDetector.IsOnAcPower()}\n" +
                    $"Dock rule: {_settings.DockDetection}\n\n" +
                    $"Active power plan: {plan}\n" +
                    $"Lid close action now: plugged in = {PowerPlanManager.LidActionName(ac)}, battery = {PowerPlanManager.LidActionName(dc)}\n" +
                    $"Hibernate after now: plugged in = {PowerPlanManager.HibernateAfterName(hAc)}, battery = {PowerPlanManager.HibernateAfterName(hDc)}" +
                    $" (DockSleep override {(_settings.DisableHibernateTimer ? "on" : "off")})\n" +
                    $"Saved originals: lid {_settings.SavedLidActions.Count}, hibernate {_settings.SavedHibernateAfter.Count}\n\n" +
                    $"Sleep delay: {_settings.DelayMinutes} min\n" +
                    $"Sleep method: {_settings.SleepMethod}\n" +
                    $"Hibernate fallback: {(_settings.HibernateFallback ? "on" : "off")}\n" +
                    $"Hardware: {SleepExecutor.GetCapabilities()}\n\n" +
                    $"Log: {Log.FilePath}";
            }
            catch (Exception ex) { text = ex.ToString(); }

            MessageBox.Show(text, "DockSleep status", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ------------------------------------------------------------------ lifecycle

        void shutdown(string reason)
        {
            if (_shutDown) { return; }
            _shutDown = true;
            Log.Write($"Shutting down ({reason}); restoring lid settings");

            _dockPoll.Stop();
            _dockDebounce.Stop();
            _uiTick.Stop();
            cancelStandbyFallback();
            safely("restore", () => _plan.RestoreAll());

            _tray.Visible = false;
            _tray.Dispose();
            _events.Dispose();
        }

        void safely(string what, Action action)
        {
            try { action(); }
            catch (Exception ex) { Log.Write($"Error during {what}: {ex.Message}"); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { shutdown("dispose"); }
            base.Dispose(disposing);
        }
    }
}
