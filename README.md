# AxisTune

A Windows app that reads supported controllers (Xbox / PlayStation / Switch Joy-Con and more),
**refines** stick & trigger input with adjustable ranges, deadzones, and response curves, then can
output a **virtual Xbox 360 controller** when AxisTune can verify its configured input-hiding targets.

Built with **.NET 10 + Avalonia**, **SDL3** (input), and **ViGEmBus + HidHide** (virtual output &
device hiding).

## Features

- **Auto-detection** of Xbox / PlayStation / Switch Pro / Joy-Con controllers.
- **Manual mapping** for unrecognized controllers — bind any physical button/axis to an Xbox control
  by pressing it ("press to bind").
- **Per-axis tuning**: input min/max, inner/outer deadzone, axis invert, and a draggable **response
  curve editor** with live preview.
- **Multiple named profiles** — create, rename, delete, and switch instantly.
- **Driver On/Off** toggle in the app and the always-visible **tray icon**.
- **Background operation**: closing the window minimizes to tray; tray → Exit fully quits and
  restores drivers.
- **Run at startup** (optional), **rumble pass-through** (game → virtual → physical).
- **Official driver release links** for ViGEmBus / HidHide. AxisTune does not download or launch driver packages until an exact version, publisher, and SHA-256 are independently verified.
- **English / Korean** UI.

## Requirements

- Windows 10/11 (x64)
- **.NET 10 Desktop Runtime** (or SDK to build)
- **ViGEmBus** and **HidHide** drivers — installable from the app's **Drivers** tab, or see
  [drivers/README.md](drivers/README.md).
- Administrator rights (required by the drivers; the app requests elevation automatically).

## Run

```powershell
dotnet build -c Release
# Launch the built exe as Administrator:
Start-Process "AxisTune.App\bin\Release\net10.0-windows\AxisTune.exe" -Verb RunAs
```
> `dotnet run` fails because the app manifest requires elevation — run the built `AxisTune.exe`
> as Administrator instead. Pass `--minimized` to start hidden in the tray.

## Test

```powershell
dotnet test
```
Then verify end-to-end with a gamepad tester (e.g. https://hardwaretester.com/gamepad or `joy.cpl`).
The app reports the virtual slot only after output connects and keeps virtual output off when it cannot
verify a safe HidHide configuration.

## Project structure

```
AxisTune.Core    Processing pipeline · response curves (LUT) · axis math · mapping · profiles  (UI/driver-free, tested)
AxisTune.Input   SDL3 device enumeration/classification · polling · raw joystick · rumble out
AxisTune.Output  ViGEm virtual Xbox 360 pad · HidHide hiding/whitelist
AxisTune.App     Avalonia UI · tray · engine (hot loop) · settings · localization
AxisTune.Core.Tests   xUnit unit tests
```

## Installer (GitHub Actions)

A **manual-only** workflow builds a Windows installer. It never runs automatically — trigger it from
the repo's **Actions → Build Installer → Run workflow** (requires the workflow to be on the default
branch). It publishes the app (self-contained by default — no .NET install needed on the target),
packages it with Inno Setup, and uploads `AxisTune-Setup-<version>.exe` as a build artifact.
See [.github/workflows/build-installer.yml](.github/workflows/build-installer.yml) and
[installer/AxisTune.iss](installer/AxisTune.iss).

## Limitations

- HidHide configuration and a device-list read-back do not prove that every game API is blocked.
  DirectInput currently targets only the selected HID interface; parent USB/Bluetooth nodes are not
  hidden because they can affect unrelated functions or devices. Xbox/XInput devices remain unsupported
  for virtual output unless their related XUSB/base nodes can be verified by the installed driver
  inventory. Raw Input and device-stack recreation can still expose physical input to some applications.
  AxisTune therefore leaves virtual output off when it cannot confirm its safe target configuration.

## License / drivers

ViGEmBus and HidHide are open-source drivers by Nefarius and are governed by their own licenses.
