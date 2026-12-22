using System;
using System.Collections.Generic;

namespace HardwareMonitor.Core
{
    // NaN means "this counter is not available on this PC".
    public sealed class DiskSample { public string Name; public double ReadBps = double.NaN, WriteBps = double.NaN, ActivePct = double.NaN; }
    public sealed class VolumeSample { public string Name; public long TotalBytes, FreeBytes; }
    public sealed class DiskHealth { public string Name, Media, Health, Operational; }
    public sealed class GpuSample { public string Name; public double Load3D = double.NaN, LoadCopy = double.NaN, LoadVideo = double.NaN; public double MemoryBytes = double.NaN; }
    public sealed class NetSample { public string Name; public double SendBps = double.NaN, ReceiveBps = double.NaN; }
    public sealed class ProcSample { public string Name; public int Count; public long Bytes; }

    public sealed class BatterySample
    {
        public double Percent = double.NaN;
        public bool? Charging;
        public double RateWatts = double.NaN; // positive: charging, negative: discharging
        public bool RateKnown => !double.IsNaN(RateWatts);
    }

    public sealed class ThermalReading { public string Name; public double Celsius; }

    /// <summary>One second of readings.</summary>
    public sealed class Sample
    {
        public DateTime Time;
        public double CpuTotal = double.NaN;
        public List<double> Cores = new List<double>();
        public double ClockMhz = double.NaN;
        public double Processes = double.NaN, Threads = double.NaN;
        public TimeSpan Uptime;
        public long MemTotal, MemAvailable, CommitUsed, CommitLimit;
        public List<ProcSample> TopProcesses = new List<ProcSample>();
        public List<DiskSample> Disks = new List<DiskSample>();
        public List<VolumeSample> Volumes = new List<VolumeSample>();
        public List<DiskHealth> Health = new List<DiskHealth>();
        public bool HealthRead;
        public List<GpuSample> Gpus = new List<GpuSample>();
        public bool GpuRead;
        public List<string> GpuNames = new List<string>();
        public List<NetSample> Nets = new List<NetSample>();
        public BatterySample Battery; // null: no battery
        public List<ThermalReading> Temps = new List<ThermalReading>();
        public string CpuName;

        public double MemUsedPct => MemTotal <= 0 ? double.NaN : 100.0 * (MemTotal - MemAvailable) / MemTotal;

        public double DiskActiveMax()
        {
            var m = double.NaN;
            foreach (var d in Disks) if (!double.IsNaN(d.ActivePct) && (double.IsNaN(m) || d.ActivePct > m)) m = d.ActivePct;
            return m;
        }

        public double DiskTotalBps()
        {
            var t = double.NaN;
            foreach (var d in Disks)
            {
                if (!double.IsNaN(d.ReadBps)) t = (double.IsNaN(t) ? 0 : t) + d.ReadBps;
                if (!double.IsNaN(d.WriteBps)) t = (double.IsNaN(t) ? 0 : t) + d.WriteBps;
            }
            return t;
        }

        public double NetReceiveBps() => SumNet(n => n.ReceiveBps);
        public double NetSendBps() => SumNet(n => n.SendBps);

        private double SumNet(Func<NetSample, double> f)
        {
            var t = double.NaN;
            foreach (var n in Nets) { var v = f(n); if (!double.IsNaN(v)) t = (double.IsNaN(t) ? 0 : t) + v; }
            return t;
        }
    }
}
