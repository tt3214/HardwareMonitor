using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using HardwareMonitor.Core;
using HardwareMonitor.Sys;

namespace HardwareMonitor.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        private static int Main(string[] args)
        {
            Run("Bytes: units and rounding", () =>
            {
                Assert(Format.Bytes(0) == "0 bytes" && Format.Bytes(512) == "512 bytes");
                Assert(Format.Bytes(1536) == "1.5 KB", Format.Bytes(1536));
                Assert(Format.Bytes(16L << 30) == "16 GB");
                Assert(Format.Bytes(1024L * 1024 * 1023 + 1024 * 1000) == "1 GB", Format.Bytes(1024L * 1024 * 1023 + 1024 * 1000));
                Assert(Format.Bytes(-5) == "0 bytes");
                Assert(Format.Bytes(double.NaN) == Format.Unavailable);
            });
            Run("Rate wording", () =>
            {
                Assert(Format.Rate(0) == "0 KB/s" && Format.Rate(500) == "<1 KB/s");
                Assert(Format.Rate(1536) == "1.5 KB/s", Format.Rate(1536));
                Assert(Format.Rate(5.5 * 1024 * 1024) == "5.5 MB/s", Format.Rate(5.5 * 1024 * 1024));
                Assert(Format.Rate(250.0 * 1024 * 1024) == "250 MB/s");
                Assert(Format.Rate(double.NaN) == Format.Unavailable && Format.Rate(-3) == "0 KB/s");
            });
            Run("Percent clamps and handles missing counters", () =>
            {
                Assert(Format.Percent(23.4) == "23%" && Format.Percent(140) == "100%" && Format.Percent(-2) == "0%");
                Assert(Format.Percent(double.NaN) == "counter unavailable");
            });
            Run("Clock and uptime wording", () =>
            {
                Assert(Format.Clock(3100) == "3.10 GHz" && Format.Clock(800) == "800 MHz" && Format.Clock(double.NaN) == Format.Unavailable && Format.Clock(0) == Format.Unavailable);
                Assert(Format.Uptime(TimeSpan.FromSeconds(75)) == "1m 15s");
                Assert(Format.Uptime(new TimeSpan(0, 3, 4, 5)) == "3h 4m 5s");
                Assert(Format.Uptime(new TimeSpan(2, 3, 4, 5)) == "2d 3h 4m");
                Assert(Format.Uptime(TimeSpan.FromMinutes(-1)) == "0m 0s");
            });
            Run("Rate from cumulative values", () =>
            {
                Assert(Math.Abs(Rates.PerSecond(1000, 3000, 2) - 1000) < 1e-9);
                Assert(Rates.PerSecond(5000, 5000, 1) == 0);
                Assert(Rates.PerSecond(5000, 100, 1) == 0, "counter reset must not give a negative or huge speed");
                Assert(Rates.PerSecond(0, 100, 0) == 0 && Rates.PerSecond(0, 100, -1) == 0);
                Assert(Math.Abs(Rates.PerSecond(0, 1500, 1.5) - 1000) < 1e-9);
            });
            Run("Ring buffer keeps the newest values in order", () =>
            {
                var r = new Ring(3);
                Assert(r.Count == 0 && r.ToArray().Length == 0 && r.Max() == 0);
                r.Add(1); r.Add(2);
                Assert(r.ToArray().SequenceEqual(new double[] { 1, 2 }));
                r.Add(3); r.Add(4); r.Add(5);
                Assert(r.Count == 3 && r.ToArray().SequenceEqual(new double[] { 3, 4, 5 }), string.Join(",", r.ToArray()));
                Assert(r.Max() == 5);
                r.Add(double.NaN);
                Assert(r.Max() == 5 && r.Count == 3);
                var threw = false; try { new Ring(0); } catch (ArgumentOutOfRangeException) { threw = true; }
                Assert(threw);
            });
            Run("Thermal: tenths of Kelvin to Celsius", () =>
            {
                Assert(Thermal.DeciKelvinToCelsius(3032) == 30.1, "" + Thermal.DeciKelvinToCelsius(3032));
                Assert(Thermal.DeciKelvinToCelsius(2732) == -0.0 || Thermal.DeciKelvinToCelsius(2732) == 0.1 || Thermal.DeciKelvinToCelsius(2732) == 0);
                Assert(Thermal.DeciKelvinToCelsius(0) == null, "zero is a missing value");
                Assert(Thermal.DeciKelvinToCelsius(double.NaN) == null);
                Assert(Thermal.DeciKelvinToCelsius(9999) == null, "726 C is not a real temperature");
                Assert(Thermal.DeciKelvinToCelsius(10) == null, "-272 C is not real");
                Assert(Thermal.KelvinToCelsius(320) == 46.9, "" + Thermal.KelvinToCelsius(320));
                Assert(Format.Celsius(null) == "Not available" && Format.Celsius(46.9) == "46.9 °C");
            });
            Run("Chart axis ceiling", () =>
            {
                Assert(Format.NiceCeiling(0, 1024) == 1024 && Format.NiceCeiling(3000, 1024) == 5000);
                Assert(Format.NiceCeiling(5000000, 1) == 5000000 && Format.NiceCeiling(5000001, 1) == 10000000);
                Assert(Format.NiceCeiling(double.NaN, 7) == 7);
            });
            Run("Disk health and media wording", () =>
            {
                Assert(Sampler.HealthText(0) == "Healthy" && Sampler.HealthText(1) == "Warning" && Sampler.HealthText(2) == "Unhealthy" && Sampler.HealthText(5) == "Unknown" && Sampler.HealthText(null) == "Unknown");
                Assert(Sampler.MediaText(3) == "HDD" && Sampler.MediaText(4) == "SSD" && Sampler.MediaText(0) == "");
                Assert(Sampler.OperationalText(new ushort[] { 2 }) == "OK" && Sampler.OperationalText(null) == "");
            });
            Run("Sample data renders every section", () =>
            {
                var s = Samples.Example(new DateTime(2026, 12, 22, 9, 0, 0));
                var rows = Report.Rows(s);
                var heads = rows.Where(r => r.Kind == RowKind.Heading).Select(r => r.Label).ToArray();
                Assert(heads.SequenceEqual(new[] { "Processor", "Memory", "Disks", "Graphics", "Network", "Battery", "Temperatures" }), string.Join(",", heads));
                Assert(rows.Count(r => r.Label != null && r.Label.StartsWith("Core ")) == 12);
                var text = Report.ToText(s, new DateTime(2026, 12, 22, 9, 0, 0));
                Assert(text.Contains("Hardware Monitor snapshot, 2026-12-22 09:00:00") && text.Contains("Not available without a driver") && text.Contains("examplebrowser (14)"));
                Assert(text.Contains("Wi-Fi 6") && text.Contains("down 2.3 MB/s"), text);
            });
            Run("Temperatures: honest wording with and without a reading", () =>
            {
                var s = Samples.Example(DateTime.Now);
                var none = Report.ToText(s, DateTime.Now);
                Assert(none.Contains("CPU / GPU:") && none.Contains("without a driver") && none.Contains("installs no driver"));
                s.Temps.Add(new ThermalReading { Name = Sampler.AcpiLabel, Celsius = 41.5 });
                var some = Report.ToText(s, DateTime.Now);
                Assert(some.Contains("ACPI thermal zone (motherboard estimate, not CPU core)") && some.Contains("41.5 °C") && !some.Contains("CPU / GPU:"));
            });
            Run("Missing counters never throw and show 'counter unavailable'", () =>
            {
                var s = new Sample();
                var text = Report.ToText(s, DateTime.Now);
                Assert(text.Contains("counter unavailable") && text.Contains("Processor"));
                Assert(double.IsNaN(s.DiskTotalBps()) && double.IsNaN(s.NetReceiveBps()) && double.IsNaN(s.MemUsedPct) && double.IsNaN(s.DiskActiveMax()));
                s.Disks.Add(new DiskSample { Name = "0 C:", ReadBps = 100, WriteBps = double.NaN, ActivePct = 5 });
                Assert(s.DiskTotalBps() == 100 && s.DiskActiveMax() == 5);
            });
            Run("No battery means no battery section", () =>
            {
                var s = Samples.Example(DateTime.Now); s.Battery = null;
                Assert(!Report.Rows(s).Any(r => r.Label == "Battery"));
            });
            Run("Sample data is made up", () =>
            {
                var s = Samples.Example(DateTime.Now);
                Assert(s.CpuName.StartsWith("Example") && s.Nets[0].Name.StartsWith("Example") && s.Health[0].Name.StartsWith("Example"));
            });

            if (args.Contains("--live"))
            {
                Run("LIVE: counters are created, 5 samples are in sane ranges", () =>
                {
                    var got = new List<Sample>();
                    var sw = Stopwatch.StartNew();
                    using (var sampler = new Sampler())
                    {
                        sampler.Updated += s => { lock (got) got.Add(s); };
                        sampler.Start();
                        var deadline = DateTime.UtcNow.AddSeconds(60);
                        while (true) { lock (got) if (got.Count >= 5) break; if (DateTime.UtcNow > deadline) break; Thread.Sleep(100); }
                        Console.WriteLine($"    first 5 samples after {sw.ElapsedMilliseconds} ms; counters: {sampler.CounterCount}; unavailable: {(sampler.MissingCounters.Count == 0 ? "none" : string.Join(", ", sampler.MissingCounters))}");
                    }
                    Sample[] list; lock (got) list = got.ToArray();
                    Assert(list.Length >= 5, "got " + list.Length + " samples");
                    var last = list[list.Length - 1];
                    foreach (var s in list)
                    {
                        Assert(double.IsNaN(s.CpuTotal) || (s.CpuTotal >= 0 && s.CpuTotal <= 100), "cpu " + s.CpuTotal);
                        Assert(s.Cores.All(c => double.IsNaN(c) || (c >= 0 && c <= 100)), "core");
                        Assert(s.MemTotal > 0 && s.MemAvailable > 0 && s.MemAvailable <= s.MemTotal, "memory");
                        Assert(s.MemUsedPct > 0 && s.MemUsedPct < 100, "memory %");
                        Assert(s.Uptime > TimeSpan.Zero, "uptime");
                    }
                    Console.WriteLine($"    cpu {Format.Percent(last.CpuTotal)}, {last.Cores.Count} cores, clock {Format.Clock(last.ClockMhz)}, processes {last.Processes}, threads {last.Threads}");
                    Console.WriteLine($"    memory {Format.Percent(last.MemUsedPct)}, disks {last.Disks.Count}, volumes {last.Volumes.Count}, gpu entries {last.Gpus.Count} (read: {last.GpuRead}), adapters {last.Nets.Count}, battery: {(last.Battery == null ? "none" : "yes")}, temperatures: {last.Temps.Count}");
                    Console.WriteLine($"    top programs: {last.TopProcesses.Count}, disk health rows: {last.Health.Count} (read: {last.HealthRead})");
                    Assert(!double.IsNaN(last.Processes) && last.Processes > 10 && last.Threads > last.Processes, "process counts");
                    Assert(last.Volumes.Count > 0 && last.Volumes.All(v => v.FreeBytes >= 0 && v.FreeBytes <= v.TotalBytes), "volumes");
                    Assert(last.Disks.All(d => (double.IsNaN(d.ActivePct) || (d.ActivePct >= 0 && d.ActivePct <= 100)) && !(d.ReadBps < 0)), "disks");
                    Assert(last.Gpus.All(g => g.Load3D >= 0 && g.Load3D <= 100 && g.LoadCopy >= 0 && g.LoadVideo >= 0), "gpu");
                    Assert(last.Nets.All(n => !(n.ReceiveBps < 0) && !(n.SendBps < 0)), "network");
                    Assert(last.Temps.All(t => t.Celsius > -20 && t.Celsius < 150), "temperatures");
                    var text = Report.ToText(last, DateTime.Now);
                    Assert(text.Contains("Processor") && text.Contains("Temperatures"));
                });
                Run("LIVE: own CPU use over 10 s stays small", () =>
                {
                    using (var sampler = new Sampler())
                    {
                        var n = 0;
                        sampler.Updated += s => Interlocked.Increment(ref n);
                        sampler.Start();
                        while (Volatile.Read(ref n) < 3) Thread.Sleep(100); // set-up is excluded
                        var p = Process.GetCurrentProcess();
                        p.Refresh();
                        var cpu0 = p.TotalProcessorTime; var sw = Stopwatch.StartNew();
                        Thread.Sleep(10000);
                        p.Refresh();
                        var used = (p.TotalProcessorTime - cpu0).TotalSeconds;
                        var wall = sw.Elapsed.TotalSeconds;
                        var ofOneCore = 100 * used / wall;
                        var ofAll = ofOneCore / Environment.ProcessorCount;
                        Console.WriteLine($"    {used:0.00} s of CPU in {wall:0.0} s = {ofOneCore:0.00}% of one core = {ofAll:0.00}% of this PC ({Environment.ProcessorCount} logical processors); {Volatile.Read(ref n)} samples");
                        Assert(ofAll < 1.0, "average CPU of the whole PC " + ofAll.ToString("0.00") + "%");
                    }
                });
            }

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string detail = "") { if (!condition) throw new Exception("assertion failed " + detail); }
    }
}

