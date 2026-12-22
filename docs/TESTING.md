# Hardware Monitor: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Hardware | Laptop, 16 logical processors, one battery, three physical-disk counter instances, integrated and discrete graphics |
| Date | 2026-12-22 |

## Automated tests
`cd tests; dotnet run -c Release -- --live`: 16 passed, 0 failed (14 unit tests, 2 live tests).
- Unit: byte and speed formatting, percent clamping, "counter unavailable" for missing values, clock and uptime
  wording, speed from cumulative values (including a counter reset and a zero interval), ring buffer for the charts,
  thermal conversion (tenths of Kelvin and Kelvin to Celsius, implausible values rejected), chart axis scaling, disk
  health wording, section layout and text of the snapshot from made-up data, honest temperature wording, an empty
  sample (nothing throws), no battery section without a battery.
- Live: counters created in about 4 s; 5 samples all in sane ranges (CPU and cores 0-100 %, memory, process and thread
  counts, volumes, disks, GPU, network, temperatures within -20..150 C).
- Live: the app's own CPU over 10 s was 0.14-0.20 % of the whole PC (2-3 % of one core, 16 logical processors).

## Manual checks
- [x] Release exe: polled `Process.Responding` every 100 ms for 6 s, never "Not responding"; idle CPU stayed low and the process exited on close.
- [x] Sample data (`WUH_SAMPLE`) renders in light and dark, scrolled to the end, and in compact mode (release exe used for screenshots).
- [x] The temperatures section says "Not available without a driver" with the reason when no value is reported.

## Not tested
- [ ] Pause, Copy snapshot, Always on top and the Compact checkbox clicked in the running window (the snapshot text is unit tested).
- [ ] "Run as admin" and what an elevated copy shows for the ACPI thermal zone.
- [ ] A PC with corrupted or missing performance counters (the code returns NaN or empty lists, but this was not tried on real broken counters).
- [ ] Desktop PCs, several GPUs, several batteries, USB or HDD disks, unhealthy disks (Warning or Unhealthy wording).
- [ ] The charging case and the battery rate on a battery that does not report one (only unit-tested with made-up data).
- [ ] Windows 10, domain-joined PCs, High DPI (150 % and above), long sessions (memory growth over hours).
- [ ] Whether a PC with a non-English Windows names the performance counters differently (counters are opened by English name).

