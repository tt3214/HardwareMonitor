using System;

namespace HardwareMonitor.Core
{
    /// <summary>Made-up data for website screenshots (WUH_SAMPLE=1). No real machine, adapter or serial names.</summary>
    public static class Samples
    {
        public static Sample Example(DateTime now, int step = 0)
        {
            var s = new Sample
            {
                Time = now, CpuName = "Example Core 7 1350U", CpuTotal = Cpu(step), ClockMhz = 3100, Processes = 214, Threads = 2890,
                Uptime = new TimeSpan(1, 6, 12, 40),
                MemTotal = 16L << 30, MemAvailable = 6200L << 20, CommitUsed = 14L << 30, CommitLimit = 27L << 30,
                HealthRead = true, GpuRead = true,
            };
            var rnd = new[] { 31, 22, 45, 18, 60, 27, 12, 38, 25, 41, 19, 33 };
            for (var i = 0; i < 12; i++) s.Cores.Add(Math.Min(100, rnd[i] + (step % 7)));
            s.TopProcesses.Add(new ProcSample { Name = "examplebrowser", Count = 14, Bytes = 1800L << 20 });
            s.TopProcesses.Add(new ProcSample { Name = "exampleeditor", Count = 3, Bytes = 920L << 20 });
            s.TopProcesses.Add(new ProcSample { Name = "examplechat", Count = 5, Bytes = 610L << 20 });
            s.TopProcesses.Add(new ProcSample { Name = "explorer", Count = 1, Bytes = 240L << 20 });
            s.TopProcesses.Add(new ProcSample { Name = "examplemail", Count = 1, Bytes = 190L << 20 });
            s.Disks.Add(new DiskSample { Name = "0 C:", ReadBps = 4.2e6 + step * 1e5, WriteBps = 1.1e6, ActivePct = 14 });
            s.Volumes.Add(new VolumeSample { Name = "C:", TotalBytes = 510000000000, FreeBytes = 212000000000 });
            s.Health.Add(new DiskHealth { Name = "Example NVMe 512GB", Media = "SSD", Health = "Healthy", Operational = "OK" });
            s.Gpus.Add(new GpuSample { Name = "GPU 0", Load3D = 12, LoadCopy = 1, LoadVideo = 0, MemoryBytes = 420L << 20 });
            s.GpuNames.Add("Example Graphics (integrated)");
            s.Nets.Add(new NetSample { Name = "Example Wi-Fi 6 Adapter", ReceiveBps = 2.4e6, SendBps = 3.1e5 });
            s.Battery = new BatterySample { Percent = 78, Charging = false, RateWatts = -8.4 };
            return s;
        }

        /// <summary>Smooth made-up history for chart screenshots.</summary>
        public static double Cpu(int i) => Math.Round(Math.Max(3, Math.Min(98, 30 + 22 * Math.Sin(i / 5.0) + 12 * Math.Sin(i / 1.7))));
        public static double Mem(int i) => 54 + i * 0.05 + 2 * Math.Sin(i / 9.0);
        public static double Disk(int i) => Math.Max(0, 3e6 + 2.5e6 * Math.Sin(i / 4.0) + (i % 17 == 0 ? 2e7 : 0));
        public static double NetDown(int i) => Math.Max(0, 1.5e6 + 1.2e6 * Math.Sin(i / 6.0));
        public static double NetUp(int i) => Math.Max(0, 2e5 + 1.5e5 * Math.Sin(i / 3.0));
    }
}
