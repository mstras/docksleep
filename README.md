# DockSleep

A small Windows tray app that does two things:

1. **Docked → clamshell works.** While you're on the dock, closing the lid does nothing, so you can keep
   working on the external monitors.
2. **Undocked with the lid closed → sleep.** If you pull the laptop off the dock with the lid shut, it goes
   to sleep after a countdown (5 minutes by default). Plugging back into the dock or opening the lid cancels
   the countdown.

When you're undocked with the lid open, your normal Windows lid setting is put back. So if your normal
setting is Sleep, closing the lid away from the dock still sleeps right away, the same as before.

The approach comes from [PowerSwitcher](https://github.com/ChangemakerStudios/PowerSwitcher): both apps use
the same `powrprof.dll` calls to read and write power-plan values. DockSleep works alongside it: when you
switch plans, DockSleep puts the old plan back and applies its setting to the new one.

## How it works

| Situation                          | Lid-close action          | Countdown |
|------------------------------------|---------------------------|-----------|
| Docked (lid open or closed)        | Do nothing                | –         |
| Undocked, lid open                 | Your original setting     | –         |
| Undocked, lid closed               | left as is                | runs, then sleeps |

* **Lid state:** Windows' `GUID_LIDSWITCH_STATE_CHANGE` notification, which arrives even when the lid
  action is "Do nothing".
* **Docked:** by default, "at least one active external monitor" (HDMI, DisplayPort, USB-C, DisplayLink).
  The tray menu can switch this to *AC power*, *monitor or AC*, or *monitor and AC*. Dock changes are
  debounced for 2.5 seconds, because docks bring their devices up and down in bursts. A 30-second poll
  backs this up.
* **Plan changes:** the active plan's *Buttons → Lid close action* (AC and DC). The originals are saved to
  `%APPDATA%\DockSleep\settings.json` before any change (the same goes for *Hibernate after*, below). They're put back when you exit, sign out or shut
  down. If the app crashes, they're restored the next time it runs.
* **Sleep method (Automatic):** S3 machines use `SetSuspendState`. Modern Standby machines use a
  display-off request, which is how those machines enter standby. You can force Sleep or Hibernate from the
  tray menu.
* **Hibernate fallback (off by default):** under *Sleep method*, you can have it hibernate if standby hasn't
  started within 3 minutes. It's off by default because a hibernated laptop won't wake when you plug it back
  into the dock; a laptop in Modern Standby usually will.
* **Never auto-hibernate while asleep (on by default):** while DockSleep runs, it sets the active plan's
  *Sleep → Hibernate after* to Never, on both AC and battery, and puts the original value back on exit.
  Otherwise Windows moves a sleeping laptop into hibernate after a set time (180 minutes on Huawei
  laptops), and after that, docking can't wake it. The trade-off is that standby keeps drawing a little
  battery, so a laptop left asleep for days off the charger will run down instead of hibernating.

No admin rights are needed.

## Tray menu

* Status (docked or undocked, lid open or closed) and a live countdown
* **Sleep after undocking with lid closed:** 1, 2, 3, **5**, 10, 15 or 30 minutes
* **Count as docked when:** an external monitor is connected / plugged into power / either / both
* **Sleep method:** Automatic, Sleep or Hibernate, plus the hibernate-fallback and never-auto-hibernate toggles
* **Start with Windows** (adds an `HKCU\...\Run` entry)
* **Status details…:** displays it sees, the current lid action and the hardware's sleep support
* **Test: sleep now**
* **Open log:** `%LOCALAPPDATA%\DockSleep\DockSleep.log`
* **Exit:** restores your lid setting

## Build

The GitHub Actions workflow (`.github/workflows/build.yml`) runs the logic tests and builds self-contained,
single-file `DockSleep-x64.exe` and `DockSleep-arm64.exe` files, uploaded as workflow artifacts. Pushing a
`v*` tag also attaches them to a release.

To build locally on Windows with the .NET 10 SDK:

```powershell
dotnet run --project tests/DockSleep.Core.Tests          # logic tests
dotnet publish src/DockSleep -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out
```

## Layout

```
src/DockSleep.Core/      Platform-neutral decision logic (SleepController, DockRule)
src/DockSleep/           Windows tray app (WinForms)
  Interop/               powrprof/user32 P/Invoke, display detection, power-plan overrides, sleep
tests/DockSleep.Core.Tests     Logic tests (no NuGet needed)
tests/InteropCompileCheck      Compiles the interop code on any OS
```

## Things to know

* **Group Policy:** if your IT department manages the lid-close action through Group Policy, Windows ignores
  the plan value, and DockSleep can't change it. *Status details…* shows the value Windows actually has.
* **Modern Standby:** some drivers or apps (for example, an active call or a download) can keep a
  Modern Standby laptop awake. Turn on the hibernate fallback if that happens to you.
* **Monitor-only rule:** if you sometimes use a portable USB-C monitor away from the dock, switch the rule to
  *External monitor and power*.

## License

Copyright © 2026 Michael Strasser. All rights reserved. The source code is published for viewing only: it may not be used, copied, modified, hosted or redistributed without written permission. See [LICENSE](LICENSE).
