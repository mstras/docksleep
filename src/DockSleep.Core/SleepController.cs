using System;

namespace DockSleep.Core
{
    /// <summary>What the Windows lid-close action should be right now.</summary>
    public enum LidPolicy
    {
        /// <summary>Leave whatever is currently set alone.</summary>
        Unchanged,
        /// <summary>Lid close = "Do nothing", so clamshell mode works on the dock.</summary>
        DoNothing,
        /// <summary>Put back the user's own lid-close action (usually Sleep).</summary>
        Original
    }

    /// <summary>Runs a callback later. Abstracted so the logic can be tested without real time passing.</summary>
    public interface IScheduler
    {
        DateTime UtcNow { get; }
        IDisposable Schedule(TimeSpan delay, Action action);
    }

    /// <summary>
    /// The decision logic, with no Windows dependencies:
    ///  * Docked                      -> lid close does nothing (clamshell works).
    ///  * Undocked with the lid open  -> the user's normal lid action is restored.
    ///  * Undocked with the lid shut  -> count down, then ask for sleep. Re-docking or opening the lid cancels.
    /// The lid policy is never changed while undocked with the lid shut, so switching it can't itself trip a sleep.
    /// </summary>
    public sealed class SleepController
    {
        readonly IScheduler _scheduler;
        IDisposable _countdown;
        TimeSpan _delay;

        public SleepController(IScheduler scheduler, TimeSpan delay)
        {
            _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
            _delay = delay;
        }

        /// <summary>Null until Windows has reported it.</summary>
        public bool? LidOpen { get; private set; }

        /// <summary>Null until the first dock check.</summary>
        public bool? Docked { get; private set; }

        /// <summary>When the pending sleep will happen, or null if none is pending.</summary>
        public DateTime? SleepDueUtc { get; private set; }

        public bool CountdownActive => _countdown != null;

        public TimeSpan Delay
        {
            get => _delay;
            set
            {
                if (value == _delay) { return; }
                _delay = value;
                if (_countdown != null) { cancelCountdown(); evaluate(); }
                else { StateChanged?.Invoke(); }
            }
        }

        public LidPolicy DesiredLidPolicy
        {
            get
            {
                if (Docked == true) { return LidPolicy.DoNothing; }
                if (Docked == false && LidOpen == true) { return LidPolicy.Original; }
                return LidPolicy.Unchanged;
            }
        }

        /// <summary>Raised when the countdown runs out and the machine should go to sleep.</summary>
        public event Action SleepRequested;

        /// <summary>Raised after any change to lid, dock, countdown or desired policy.</summary>
        public event Action StateChanged;

        public void SetLidOpen(bool open)
        {
            if (LidOpen == open) { return; }
            LidOpen = open;
            evaluate();
        }

        public void SetDocked(bool docked)
        {
            if (Docked == docked) { return; }
            Docked = docked;
            evaluate();
        }

        /// <summary>The machine is about to sleep (for any reason): drop the countdown.</summary>
        public void OnSuspending()
        {
            cancelCountdown();
            StateChanged?.Invoke();
        }

        /// <summary>Back from sleep: start over, so a wake in a bag still ends in sleep after the delay.</summary>
        public void OnResumed()
        {
            cancelCountdown();
            evaluate();
        }

        /// <summary>True while conditions call for sleep (undocked, lid shut).</summary>
        public bool ShouldSleep => LidOpen == false && Docked == false;

        void evaluate()
        {
            if (ShouldSleep)
            {
                if (_countdown == null)
                {
                    SleepDueUtc = _scheduler.UtcNow + _delay;
                    _countdown = _scheduler.Schedule(_delay, fire);
                }
            }
            else
            {
                cancelCountdown();
            }

            StateChanged?.Invoke();
        }

        void fire()
        {
            _countdown = null;
            SleepDueUtc = null;

            if (ShouldSleep) { SleepRequested?.Invoke(); }
            StateChanged?.Invoke();
        }

        void cancelCountdown()
        {
            _countdown?.Dispose();
            _countdown = null;
            SleepDueUtc = null;
        }
    }
}
