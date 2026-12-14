# One / BatteryHub

One packages the standalone, unmodified BatteryHub v1.1.4 (formerly Wireless Device Battery Monitor) and HeadsetControl v4.3.0. No second installer, tray process, runtime, service or autostart entry is needed. Use `tools/BatteryHub/Stage.ps1` on a fresh One installer payload. It verifies all four portable ZIP members and places GPL licenses/notices and exact corresponding source archives (including pinned HIDAPI) alongside the executables. Do not copy binaries from a live installation or use an unpinned version.

- [BatteryHub v1.1.4 release and exact portable ZIP](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/releases/tag/v1.1.4).
- [BatteryHub v1.1.4 source and build scripts](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.4), GPL-3.0-or-later.
- [HeadsetControl v4.3.0 Windows build recipe](https://github.com/Sapd/HeadsetControl/blob/4.3.0/.github/workflows/build-artifacts.yml) and [upstream corresponding source archive](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/releases/download/v1.1.4/headsetcontrol-4.3.0.tar.gz).
- [HIDAPI 0.15.0 Windows port](https://github.com/microsoft/vcpkg/tree/9e593bb18ea69cc5095e012465dcd675a822ed0d/ports/hidapi), with corresponding upstream source and original notices included.

## What runs

One's normal battery card still reads Bluetooth via Windows, the existing Logitech HID++ receiver path, and the narrowly scoped VGN Dragonfly CompX path. Removing BatteryHub does not disable those reads.

The additional check is explicitly launched in System with **Find more devices → Check once**. It calls a pinned binary by full path with the single fixed argument `--json`, bounds output and lifetime and displays only real connected-device readings. Unknown levels and disconnected devices are ignored. Coarse levels such as Xbox XInput are labeled as levels, never converted into invented percentages. Nothing starts on install, login or discovery. Output is not uploaded or logged.

BatteryHub's one-shot runs active vendor battery queries; this can briefly affect some devices and is not the same as passive Windows metadata. Do not automatically start the stock helper or enable experimental polling, headphone controls, report/dump, idle disconnect or updates. In this upstream Windows tag, `--json --demo` is a real scan because JSON routing takes precedence over demo mode; tests use synthetic JSON instead. Specific models/firmware and connection modes determine support.

The native VGN path only queries allowlisted F503/F505/F506 devices on the 17-byte FF02:0002 control collection, checks status before requesting charge and stops on explicit offline. A marked last reading may be retained for up to two minutes while that receiver is attached. It cannot generate notifications and isn't substituted for a new result.
