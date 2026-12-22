using System;
using System.Collections.Generic;
using System.Text;

namespace HardwareMonitor.Core
{
    public enum RowKind { Heading, Normal, Note }

    public sealed class Row
    {
        public RowKind Kind;
        public string Label, Value;
        public double Fraction = double.NaN; // 0..1 draws a small bar
    }

    /// <summary>Turns a sample into display rows and the "Copy snapshot" text.</summary>
    public static class Report
    {
        public const string NoDriver = "Not available without a driver";
        public const string NoDriverWhy = "Windows does not expose CPU core temperatures to normal programs, and this tool installs no driver. " +
            "Some PCs report a motherboard thermal zone, but it is often missing or a fixed value.";

        public static List<Row> Rows(Sample s)
        {
            var r = new List<Row>();
            Head(r, "Processor");
            if (!string.IsNullOrEmpty(s.CpuName)) Add(r, "Model", s.CpuName);
            Add(r, "Load (total)", Format.Percent(s.CpuTotal), s.CpuTotal / 100);
            Add(r, "Clock speed", Format.Clock(s.ClockMhz));
            Add(r, "Processes / threads", Count(s.Processes) + " / " + Count(s.Threads));
            Add(r, "Uptime", Format.Uptime(s.Uptime));
            if (s.Cores.Count == 0) Add(r, "Per-core load", Format.Unavailable);
            for (var i = 0; i < s.Cores.Count; i++) Add(r, "Core " + i, Format.Percent(s.Cores[i]), s.Cores[i] / 100);

            Head(r, "Memory");
            Add(r, "In use", s.MemTotal > 0 ? Format.Bytes(s.MemTotal - s.MemAvailable) + " of " + Format.Bytes(s.MemTotal) + " (" + Format.Percent(s.MemUsedPct) + ")" : Format.Unavailable, s.MemUsedPct / 100);
            Add(r, "Available", s.MemTotal > 0 ? Format.Bytes(s.MemAvailable) : Format.Unavailable);
            Add(r, "Committed", s.CommitLimit > 0 ? Format.Bytes(s.CommitUsed) + " of " + Format.Bytes(s.CommitLimit) : Format.Unavailable,
                s.CommitLimit > 0 ? (double)s.CommitUsed / s.CommitLimit : double.NaN);
            if (s.TopProcesses.Count == 0) Add(r, "Top programs", "Reading…");
            for (var i = 0; i < s.TopProcesses.Count; i++)
            {
                var p = s.TopProcesses[i];
                Add(r, i == 0 ? "Top programs" : "", p.Name + (p.Count > 1 ? " (" + p.Count + ")" : "") + "  " + Format.Bytes(p.Bytes));
            }
            Note(r, "Top programs are ranked by private working set. Several processes of one program are added together.");

            Head(r, "Disks");
            if (s.Disks.Count == 0) Add(r, "Activity", Format.Unavailable);
            foreach (var d in s.Disks)
                Add(r, "Disk " + d.Name, "read " + Format.Rate(d.ReadBps) + ", write " + Format.Rate(d.WriteBps) + ", active " + Format.Percent(d.ActivePct), d.ActivePct / 100);
            foreach (var v in s.Volumes)
                Add(r, "Free " + v.Name, Format.Bytes(v.FreeBytes) + " of " + Format.Bytes(v.TotalBytes), v.TotalBytes > 0 ? 1.0 - (double)v.FreeBytes / v.TotalBytes : double.NaN);
            if (!s.HealthRead) Add(r, "Health", "Reading…");
            else if (s.Health.Count == 0) Add(r, "Health", "Not available (Windows did not report it)");
            foreach (var h in s.Health) Add(r, "Health " + h.Name, h.Health + (string.IsNullOrEmpty(h.Media) ? "" : ", " + h.Media) + (string.IsNullOrEmpty(h.Operational) ? "" : ", " + h.Operational));

            Head(r, "Graphics");
            if (!s.GpuRead) Add(r, "Status", "Reading…");
            else if (s.Gpus.Count == 0) Add(r, "Utilisation", "Not available (no GPU counters on this PC)");
            foreach (var g in s.Gpus)
            {
                Add(r, g.Name, "3D " + Format.Percent(g.Load3D) + ", copy " + Format.Percent(g.LoadCopy) + ", video " + Format.Percent(g.LoadVideo), g.Load3D / 100);
                Add(r, "  Video memory in use", Format.Bytes(g.MemoryBytes));
            }
            if (s.GpuNames.Count > 0) Note(r, "Installed: " + string.Join(", ", s.GpuNames) + ".");

            Head(r, "Network");
            if (s.Nets.Count == 0) Add(r, "Adapters", Format.Unavailable);
            foreach (var n in s.Nets) Add(r, n.Name, "down " + Format.Rate(n.ReceiveBps) + ", up " + Format.Rate(n.SendBps));

            if (s.Battery != null)
            {
                Head(r, "Battery");
                Add(r, "Charge", Format.Percent(s.Battery.Percent), s.Battery.Percent / 100);
                var state = s.Battery.Charging == null ? "Unknown" : s.Battery.Charging.Value ? "Charging" : "On battery";
                Add(r, "State", state);
                Add(r, "Rate", s.Battery.RateKnown ? Math.Abs(s.Battery.RateWatts).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " W " + (s.Battery.RateWatts >= 0 ? "charging" : "discharging") : "Not reported by this battery");
            }

            Head(r, "Temperatures");
            if (s.Temps.Count == 0)
            {
                Add(r, "CPU / GPU", NoDriver);
                Note(r, NoDriverWhy);
            }
            else
            {
                foreach (var t in s.Temps) Add(r, t.Name, Format.Celsius(t.Celsius));
                Note(r, "ACPI thermal zone readings are a motherboard estimate, not CPU core temperature. " + NoDriverWhy);
            }
            return r;
        }

        private static string Count(double v) => double.IsNaN(v) ? Format.Unavailable : ((long)v).ToString();
        private static void Head(List<Row> r, string t) => r.Add(new Row { Kind = RowKind.Heading, Label = t });
        private static void Note(List<Row> r, string t) => r.Add(new Row { Kind = RowKind.Note, Label = t });
        private static void Add(List<Row> r, string l, string v, double frac = double.NaN) => r.Add(new Row { Kind = RowKind.Normal, Label = l, Value = v, Fraction = frac });

        public static string ToText(Sample s, DateTime now)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Hardware Monitor snapshot, " + now.ToString("yyyy-MM-dd HH:mm:ss"));
            var rows = Rows(s);
            var w = 0;
            foreach (var row in rows) if (row.Kind == RowKind.Normal && row.Label.Length > w) w = row.Label.Length;
            foreach (var row in rows)
            {
                switch (row.Kind)
                {
                    case RowKind.Heading: sb.AppendLine(); sb.AppendLine(row.Label); break;
                    case RowKind.Note: sb.AppendLine("  (" + row.Label + ")"); break;
                    default: sb.AppendLine("  " + (row.Label + ":").PadRight(w + 2) + row.Value); break;
                }
            }
            return sb.ToString();
        }
    }
}


