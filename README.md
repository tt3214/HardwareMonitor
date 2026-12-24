# Hardware Monitor

Live CPU, memory, disk, graphics, network and battery readings with small charts.
Part of Windows Utility Hub. One small `.exe`, no installer, no driver, no administrator rights.

## What it shows (updated every second)
- **Processor:** total and per-core load, clock speed, process and thread counts, uptime.
- **Memory:** used, available, committed, and the top 5 programs by private working set (names only, no command lines).
- **Disks:** read and write speed and active time per physical disk, free space per volume, health status (read-only).
- **Graphics:** 3D, copy and video engine load and dedicated memory per adapter, when Windows has the counters.
- **Network:** download and upload speed per adapter.
- **Battery** (if present): charge, charging or discharging, and the rate in watts when the battery reports it.
- **Temperatures:** see below.
- 60-second line charts for CPU, memory, disk and network. Pause, Copy snapshot, Always on top, Compact mode.

## About temperatures
Windows does not give normal programs CPU core temperatures. Tools that show them install a kernel driver; this
tool does not. It shows only what Windows itself reports: the ACPI thermal zone (`MSAcpi_ThermalZoneTemperature`,
often missing, sometimes a fixed value, sometimes admin-only) or the "Thermal Zone Information" counter, labelled
"motherboard estimate, not CPU core". Otherwise it says "Not available without a driver". If nothing is reported,
a "Run as admin" button offers a restart as administrator (still read-only).

## How it works
- Performance counters (`System.Diagnostics`), created once on a background thread; sampling also runs off the UI thread.
- WMI for the processor base speed, disk health (`MSFT_PhysicalDisk`), battery rate and the ACPI thermal zone.
- A counter that is missing or broken shows "counter unavailable"; the rest keeps working.
- Typical cost on the test PC: about 0.2% of the whole CPU (see docs/TESTING.md).

## Privacy
Nothing is sent anywhere or stored. "Copy snapshot" includes disk and network adapter names, so check it before sharing.

## Build and test
```powershell
cd source; dotnet build -c Release          # bin\Release\net48\HardwareMonitor.exe
cd ..\tests; dotnet run -c Release          # unit tests (made-up data only)
dotnet run -c Release -- --live             # also creates the counters, samples this PC and measures its own CPU
```

## Screenshots
`WUH_SAMPLE=1` shows made-up example data (also `bottom` scrolls to the end, `compact` ticks Compact).

## Download and verify
- Download `HardwareMonitor.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/HardwareMonitor/releases/latest).
- Check the file before running it: `(Get-FileHash .\HardwareMonitor.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/hardware-monitor

## Licence
[MIT](LICENSE).
