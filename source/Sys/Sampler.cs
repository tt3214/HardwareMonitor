using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using HardwareMonitor.Core;

namespace HardwareMonitor.Sys
{
    /// <summary>
    /// Reads the counters once a second on its own background thread. Counters are created once, off the UI thread
    /// (creating them can take seconds). Anything that is missing or fails becomes NaN or an empty list
    /// ("counter unavailable") and never throws. Read-only; no driver, no administrator rights.
    /// </summary>
    public sealed class Sampler : IDisposable
    {
        public const string AcpiLabel = "ACPI thermal zone (motherboard estimate, not CPU core)";

        public event Action<Sample> Updated;
        public volatile bool Paused;
        public int CounterCount { get; private set; }
        public List<string> MissingCounters { get; } = new List<string>();

        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private Thread _thread;

        // counters
        private PerformanceCounter _cpuTotal, _cpuPerf, _procs, _threads;
        private readonly List<PerformanceCounter> _cores = new List<PerformanceCounter>();
        private readonly Dictionary<string, PerformanceCounter[]> _disks = new Dictionary<string, PerformanceCounter[]>();
        private readonly Dictionary<string, PerformanceCounter[]> _nets = new Dictionary<string, PerformanceCounter[]>();
        private readonly List<KeyValuePair<string, PerformanceCounter>> _zones = new List<KeyValuePair<string, PerformanceCounter>>();
        private bool _netFallback;
        private readonly Dictionary<string, long[]> _netPrev = new Dictionary<string, long[]>();
        private DateTime _netPrevTime;

        private double _baseMhz = double.NaN;
        private string _cpuName;
        private List<string> _gpuNames = new List<string>();
        private volatile List<DiskHealth> _health = new List<DiskHealth>();
        private volatile bool _healthRead;
        private List<VolumeSample> _volumes = new List<VolumeSample>();
        private List<ProcSample> _top = new List<ProcSample>();
        private List<GpuSample> _gpus = new List<GpuSample>();
        private bool _gpuRead;
        private Dictionary<string, CounterSample> _gpuPrev = new Dictionary<string, CounterSample>();
        private List<ThermalReading> _temps = new List<ThermalReading>();
        private int _acpiFailures;

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "Hardware Monitor sampler", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public void Dispose()
        {
            _stop.Set();
            _thread?.Join(3000);
            foreach (var c in AllCounters()) { try { c.Dispose(); } catch { } }
            _stop.Dispose();
        }

        private IEnumerable<PerformanceCounter> AllCounters()
        {
            foreach (var c in new[] { _cpuTotal, _cpuPerf, _procs, _threads }) if (c != null) yield return c;
            foreach (var c in _cores) yield return c;
            foreach (var d in _disks.Values.Concat(_nets.Values)) foreach (var c in d) if (c != null) yield return c;
            foreach (var z in _zones) yield return z.Value;
        }

        // ── set-up ──

        private void Run()
        {
            try { Setup(); } catch { }
            if (_stop.WaitOne(1000)) return; // let rate counters build up a first interval
            var clock = Stopwatch.StartNew();
            long tick = 0;
            while (!_stop.WaitOne(0))
            {
                if (!Paused)
                {
                    try { var s = Take(tick); Updated?.Invoke(s); } catch { }
                    tick++;
                }
                var wait = (int)Math.Max(50, 1000 - (clock.ElapsedMilliseconds % 1000));
                if (_stop.WaitOne(wait)) break;
            }
        }

        private void Setup()
        {
            _cpuName = null;
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, MaxClockSpeed FROM Win32_Processor"))
                    foreach (ManagementObject o in s.Get())
                    {
                        _cpuName = Regex.Replace(((string)o["Name"] ?? "").Trim(), @"\s+", " ");
                        var mhz = Convert.ToDouble(o["MaxClockSpeed"]);
                        if (mhz > 0) _baseMhz = mhz;
                        break;
                    }
            }
            catch { MissingCounters.Add("processor name and base speed"); }

            const string pi = "Processor Information";
            _cpuTotal = Make(pi, "% Processor Utility", "_Total") ?? Make(pi, "% Processor Time", "_Total");
            if (_cpuTotal == null) MissingCounters.Add("CPU load");
            _cpuPerf = Make(pi, "% Processor Performance", "_Total");
            if (_cpuPerf == null) MissingCounters.Add("CPU clock speed");
            var useUtility = _cpuTotal != null && _cpuTotal.CounterName == "% Processor Utility";
            var coreNames = Instances(pi).Where(n => Regex.IsMatch(n, @"^\d+,\d+$"))
                .OrderBy(n => int.Parse(n.Split(',')[0])).ThenBy(n => int.Parse(n.Split(',')[1])).ToList();
            foreach (var n in coreNames)
            {
                var c = Make(pi, useUtility ? "% Processor Utility" : "% Processor Time", n);
                if (c != null) _cores.Add(c);
            }
            if (_cores.Count == 0) MissingCounters.Add("per-core load");
            _procs = Make("System", "Processes", null);
            _threads = Make("System", "Threads", null);

            SyncDisks(); SyncNets();
            if (_nets.Count == 0)
            {
                _netFallback = true; // cumulative byte counts from the network stack, speed worked out here
                MissingCounters.Add("network speed counters (using adapter totals instead)");
            }
            try
            {
                foreach (var n in Instances("Thermal Zone Information"))
                {
                    var c = Make("Thermal Zone Information", "Temperature", n);
                    if (c != null) _zones.Add(new KeyValuePair<string, PerformanceCounter>(n, c));
                }
            }
            catch { }
            CounterCount = AllCounters().Count();

            // slow, one-off reads in the background
            ThreadPool.QueueUserWorkItem(_ => { ReadGpuNames(); });
            ThreadPool.QueueUserWorkItem(_ => { ReadHealth(); });
        }

        private void SyncDisks()
        {
            var names = Instances("PhysicalDisk").Where(n => n != "_Total").OrderBy(n => n).ToList();
            if (names.SequenceEqual(_disks.Keys.OrderBy(n => n))) return;
            foreach (var d in _disks.Values) foreach (var c in d) c?.Dispose();
            _disks.Clear();
            foreach (var n in names)
                _disks[n] = new[] { Make("PhysicalDisk", "Disk Read Bytes/sec", n), Make("PhysicalDisk", "Disk Write Bytes/sec", n), Make("PhysicalDisk", "% Disk Time", n) };
        }

        private static readonly Regex SkipNet = new Regex("loopback|isatap|teredo|6to4|pseudo|kernel debug|wan miniport|virtual", RegexOptions.IgnoreCase);

        private void SyncNets()
        {
            var names = Instances("Network Interface").Where(n => !SkipNet.IsMatch(n)).OrderBy(n => n).ToList();
            if (names.SequenceEqual(_nets.Keys.OrderBy(n => n))) return;
            foreach (var d in _nets.Values) foreach (var c in d) c?.Dispose();
            _nets.Clear();
            foreach (var n in names)
                _nets[n] = new[] { Make("Network Interface", "Bytes Received/sec", n), Make("Network Interface", "Bytes Sent/sec", n) };
        }

        private static PerformanceCounter Make(string category, string counter, string instance)
        {
            try
            {
                var c = instance == null ? new PerformanceCounter(category, counter, true) : new PerformanceCounter(category, counter, instance, true);
                c.NextValue(); // first read only starts the measurement
                return c;
            }
            catch { return null; }
        }

        private static string[] Instances(string category)
        {
            try { return new PerformanceCounterCategory(category).GetInstanceNames(); }
            catch { return new string[0]; }
        }

        private static double Read(PerformanceCounter c)
        {
            if (c == null) return double.NaN;
            try { return c.NextValue(); } catch { return double.NaN; }
        }

        // ── one second ──

        private Sample Take(long tick)
        {
            var s = new Sample { Time = DateTime.Now, CpuName = _cpuName, GpuNames = _gpuNames };
            var t = Read(_cpuTotal);
            s.CpuTotal = double.IsNaN(t) ? t : Format.Clamp(t, 0, 100);
            foreach (var c in _cores) { var v = Read(c); s.Cores.Add(double.IsNaN(v) ? v : Format.Clamp(v, 0, 100)); }
            var perf = Read(_cpuPerf);
            s.ClockMhz = double.IsNaN(perf) || double.IsNaN(_baseMhz) ? double.NaN : perf / 100.0 * _baseMhz;
            s.Processes = Read(_procs);
            s.Threads = Read(_threads);
            s.Uptime = TimeSpan.FromMilliseconds(GetTickCount64());
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref m))
            {
                s.MemTotal = (long)m.ullTotalPhys; s.MemAvailable = (long)m.ullAvailPhys;
                s.CommitLimit = (long)m.ullTotalPageFile; s.CommitUsed = (long)(m.ullTotalPageFile - m.ullAvailPageFile);
            }

            if (tick % 30 == 29) { try { SyncDisks(); if (!_netFallback) SyncNets(); } catch { } }
            foreach (var kv in _disks)
            {
                var a = Read(kv.Value[2]);
                s.Disks.Add(new DiskSample { Name = kv.Key, ReadBps = Read(kv.Value[0]), WriteBps = Read(kv.Value[1]), ActivePct = double.IsNaN(a) ? a : Format.Clamp(a, 0, 100) });
            }
            if (tick % 5 == 0) _volumes = ReadVolumes();
            s.Volumes = _volumes;
            if (tick % 5 == 1) _top = ReadTopProcesses();
            s.TopProcesses = _top;
            s.Health = _health; s.HealthRead = _healthRead;
            if (tick % 300 == 299) ThreadPool.QueueUserWorkItem(_ => ReadHealth());

            if (tick % 3 == 0) ReadGpu();
            s.Gpus = _gpus; s.GpuRead = _gpuRead;

            s.Nets = _netFallback ? ReadNetsFallback() : ReadNets();

            if (tick % 5 == 3) _temps = ReadTemps();
            s.Temps = _temps;
            s.Battery = ReadBattery(tick);
            return s;
        }

        private List<NetSample> ReadNets()
        {
            var list = new List<NetSample>();
            foreach (var kv in _nets)
                list.Add(new NetSample { Name = kv.Key.Replace('[', '(').Replace(']', ')'), ReceiveBps = Read(kv.Value[0]), SendBps = Read(kv.Value[1]) });
            return TopNets(list);
        }

        private static List<NetSample> TopNets(List<NetSample> list) =>
            list.OrderByDescending(n => (double.IsNaN(n.ReceiveBps) ? 0 : n.ReceiveBps) + (double.IsNaN(n.SendBps) ? 0 : n.SendBps)).ThenBy(n => n.Name).Take(4).ToList();

        private List<NetSample> ReadNetsFallback()
        {
            var list = new List<NetSample>();
            try
            {
                var now = DateTime.UtcNow;
                var secs = (now - _netPrevTime).TotalSeconds;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPv4Statistics();
                    long[] prev;
                    var n = new NetSample { Name = ni.Description };
                    if (_netPrev.TryGetValue(ni.Id, out prev) && secs > 0)
                    {
                        n.ReceiveBps = Rates.PerSecond(prev[0], st.BytesReceived, secs);
                        n.SendBps = Rates.PerSecond(prev[1], st.BytesSent, secs);
                    }
                    _netPrev[ni.Id] = new[] { st.BytesReceived, st.BytesSent };
                    list.Add(n);
                }
                _netPrevTime = now;
            }
            catch { }
            return TopNets(list);
        }

        private static List<VolumeSample> ReadVolumes()
        {
            var list = new List<VolumeSample>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try { if (d.DriveType == DriveType.Fixed && d.IsReady) list.Add(new VolumeSample { Name = d.Name.TrimEnd('\\'), TotalBytes = d.TotalSize, FreeBytes = d.AvailableFreeSpace }); }
                    catch (IOException) { }
                }
            }
            catch { }
            return list;
        }

        private static List<ProcSample> ReadTopProcesses()
        {
            var groups = new Dictionary<string, ProcSample>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var data = new PerformanceCounterCategory("Process").ReadCategory();
                if (!data.Contains("Working Set - Private")) return new List<ProcSample>();
                foreach (System.Collections.DictionaryEntry e in data["Working Set - Private"])
                {
                    var name = Regex.Replace((string)e.Key, @"#\d+$", "");
                    if (name == "_Total" || name == "Idle") continue;
                    var bytes = ((InstanceData)e.Value).RawValue;
                    ProcSample p;
                    if (!groups.TryGetValue(name, out p)) groups[name] = p = new ProcSample { Name = name };
                    p.Count++; p.Bytes += bytes;
                }
            }
            catch { }
            return groups.Values.OrderByDescending(p => p.Bytes).Take(5).ToList();
        }

        // ── GPU ──

        private static readonly Regex GpuEng = new Regex(@"luid_(0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+)_phys_(\d+)_eng_(\d+)_engtype_(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex GpuMem = new Regex(@"luid_(0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+)_phys_(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private int _gpuPasses;

        private void ReadGpu()
        {
            _gpuPasses++;
            try
            {
                if (!PerformanceCounterCategory.Exists("GPU Engine")) { _gpus = new List<GpuSample>(); _gpuRead = true; return; }
                var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
                if (!data.Contains("Utilization Percentage")) { _gpus = new List<GpuSample>(); _gpuRead = true; return; }
                var cur = new Dictionary<string, CounterSample>();
                var engines = new Dictionary<string, double>(); // adapter|eng|type -> % summed over programs
                foreach (System.Collections.DictionaryEntry e in data["Utilization Percentage"])
                {
                    var key = (string)e.Key;
                    var sample = ((InstanceData)e.Value).Sample;
                    cur[key] = sample;
                    CounterSample prev;
                    var m = GpuEng.Match(key);
                    if (!m.Success || !_gpuPrev.TryGetValue(key, out prev)) continue;
                    var v = CounterSample.Calculate(prev, sample);
                    var k = m.Groups[1].Value.ToLowerInvariant() + "_" + m.Groups[2].Value + "|" + m.Groups[3].Value + "|" + m.Groups[4].Value;
                    double sum; engines.TryGetValue(k, out sum); engines[k] = sum + v;
                }
                _gpuPrev = cur;
                var mem = new Dictionary<string, double>();
                try
                {
                    if (PerformanceCounterCategory.Exists("GPU Adapter Memory"))
                    {
                        var md = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
                        if (md.Contains("Dedicated Usage"))
                            foreach (System.Collections.DictionaryEntry e in md["Dedicated Usage"])
                            {
                                var m = GpuMem.Match((string)e.Key);
                                if (m.Success) mem[m.Groups[1].Value.ToLowerInvariant() + "_" + m.Groups[2].Value] = ((InstanceData)e.Value).RawValue;
                            }
                    }
                }
                catch { }
                var adapters = new SortedDictionary<string, GpuSample>(StringComparer.Ordinal);
                foreach (var kv in engines)
                {
                    var parts = kv.Key.Split('|');
                    GpuSample g;
                    if (!adapters.TryGetValue(parts[0], out g)) adapters[parts[0]] = g = new GpuSample { Load3D = 0, LoadCopy = 0, LoadVideo = 0 };
                    var v = Format.Clamp(kv.Value, 0, 100);
                    if (parts[2].Equals("3D", StringComparison.OrdinalIgnoreCase)) g.Load3D = Math.Max(g.Load3D, v);
                    else if (parts[2].Equals("Copy", StringComparison.OrdinalIgnoreCase)) g.LoadCopy = Math.Max(g.LoadCopy, v);
                    else if (parts[2].StartsWith("Video", StringComparison.OrdinalIgnoreCase)) g.LoadVideo = Math.Max(g.LoadVideo, v);
                }
                foreach (var kv in adapters) { double b; kv.Value.MemoryBytes = mem.TryGetValue(kv.Key, out b) ? b : double.NaN; }
                var list = adapters.Values.ToList();
                if (list.Count > 1) list = list.Where(g => g.Load3D + g.LoadCopy + g.LoadVideo > 0 || (!double.IsNaN(g.MemoryBytes) && g.MemoryBytes > 0)).ToList();
                for (var i = 0; i < list.Count; i++) list[i].Name = "GPU " + i;
                if (list.Count == 1 && _gpuNames.Count == 1) list[0].Name = _gpuNames[0];
                _gpus = list;
                _gpuRead = _gpuPasses >= 2; // the first pass only stores a starting point
            }
            catch { _gpus = new List<GpuSample>(); _gpuRead = true; }
        }

        private void ReadGpuNames()
        {
            try
            {
                var names = new List<string>();
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    foreach (ManagementObject o in s.Get()) { var n = (o["Name"] as string)?.Trim(); if (!string.IsNullOrEmpty(n)) names.Add(n); }
                _gpuNames = names;
            }
            catch { }
        }

        // ── disk health (read-only) ──

        private void ReadHealth()
        {
            var list = new List<DiskHealth>();
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FriendlyName, HealthStatus, OperationalStatus, MediaType FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject o in s.Get())
                    {
                        list.Add(new DiskHealth
                        {
                            Name = ((o["FriendlyName"] as string) ?? "Disk").Trim(),
                            Health = HealthText(o["HealthStatus"]),
                            Media = MediaText(o["MediaType"]),
                            Operational = OperationalText(o["OperationalStatus"]),
                        });
                    }
            }
            catch { }
            _health = list;
            _healthRead = true;
        }

        public static string HealthText(object v)
        {
            switch (v == null ? -1 : Convert.ToInt32(v))
            {
                case 0: return "Healthy";
                case 1: return "Warning";
                case 2: return "Unhealthy";
                default: return "Unknown";
            }
        }

        public static string MediaText(object v)
        {
            switch (v == null ? -1 : Convert.ToInt32(v))
            {
                case 3: return "HDD";
                case 4: return "SSD";
                case 5: return "SCM";
                default: return "";
            }
        }

        public static string OperationalText(object v)
        {
            var arr = v as Array;
            if (arr == null || arr.Length == 0) return "";
            switch (Convert.ToInt32(arr.GetValue(0)))
            {
                case 2: return "OK";
                case 3: return "Degraded";
                case 5: return "Predictive failure";
                case 10: return "Stopped";
                case 0xD009: return "Offline";
                default: return "Status " + arr.GetValue(0);
            }
        }

        // ── temperatures (honest: only what Windows offers without a driver) ──

        private List<ThermalReading> ReadTemps()
        {
            var list = new List<ThermalReading>();
            if (_acpiFailures < 3)
            {
                try
                {
                    var found = new List<double>();
                    using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                        foreach (ManagementObject o in s.Get())
                        {
                            var c = Thermal.DeciKelvinToCelsius(Convert.ToDouble(o["CurrentTemperature"]));
                            if (c != null) found.Add(c.Value);
                        }
                    for (var i = 0; i < found.Count; i++) list.Add(new ThermalReading { Name = AcpiLabel + (found.Count > 1 ? " " + (i + 1) : ""), Celsius = found[i] });
                    if (found.Count == 0) _acpiFailures++; else _acpiFailures = 0;
                }
                catch { _acpiFailures++; }
            }
            if (list.Count == 0)
                foreach (var z in _zones)
                {
                    var c = Thermal.KelvinToCelsius(Read(z.Value));
                    if (c != null) list.Add(new ThermalReading { Name = AcpiLabel + (_zones.Count > 1 ? " " + z.Key : ""), Celsius = c.Value });
                }
            return list;
        }

        // ── battery (read-only) ──

        private double _batteryRate = double.NaN;

        private BatterySample ReadBattery(long tick)
        {
            SYSTEM_POWER_STATUS p;
            if (!GetSystemPowerStatus(out p) || p.BatteryFlag == 128 || p.BatteryFlag == 255) return null;
            var b = new BatterySample { Percent = p.BatteryLifePercent <= 100 ? p.BatteryLifePercent : double.NaN };
            b.Charging = (p.BatteryFlag & 8) != 0 ? true : p.ACLineStatus == 1 ? (bool?)null : false;
            if (tick % 5 == 4 || tick == 0)
            {
                try
                {
                    var rate = double.NaN;
                    using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT ChargeRate, DischargeRate FROM BatteryStatus"))
                        foreach (ManagementObject o in s.Get())
                        {
                            var ch = Convert.ToDouble(o["ChargeRate"]); var dis = Convert.ToDouble(o["DischargeRate"]);
                            if (ch > 0) rate = ch / 1000.0; else if (dis > 0) rate = -dis / 1000.0;
                            break;
                        }
                    _batteryRate = rate;
                }
                catch { _batteryRate = double.NaN; }
            }
            b.RateWatts = _batteryRate;
            if (b.Charging == null && b.RateKnown) b.Charging = b.RateWatts > 0;
            return b;
        }

        // ── native ──

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
    }
}




