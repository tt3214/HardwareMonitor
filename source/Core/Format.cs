using System;
using System.Globalization;

namespace HardwareMonitor.Core
{
    /// <summary>Pure helpers: text formatting, rates from cumulative counters, thermal unit conversion.</summary>
    public static class Format
    {
        public const string Unavailable = "counter unavailable";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static bool IsMissing(double v) => double.IsNaN(v) || double.IsInfinity(v);

        public static string Bytes(double bytes)
        {
            if (IsMissing(bytes)) return Unavailable;
            if (bytes < 0) bytes = 0;
            string[] units = { "bytes", "KB", "MB", "GB", "TB" };
            var i = 0;
            var v = bytes;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            if (i > 0 && Math.Round(v, 1) >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            if (i == 0) return Math.Round(v).ToString("0", Inv) + " bytes";
            return (v >= 100 ? v.ToString("0", Inv) : v.ToString("0.#", Inv)) + " " + units[i];
        }

        /// <summary>Speed such as "1.5 MB/s".</summary>
        public static string Rate(double bytesPerSecond)
        {
            if (IsMissing(bytesPerSecond)) return Unavailable;
            if (bytesPerSecond < 0) bytesPerSecond = 0;
            if (bytesPerSecond < 1) return "0 KB/s";
            if (bytesPerSecond < 1024) return "<1 KB/s";
            string[] units = { "KB/s", "MB/s", "GB/s" };
            var v = bytesPerSecond / 1024;
            var i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return (v >= 100 ? v.ToString("0", Inv) : v.ToString("0.#", Inv)) + " " + units[i];
        }

        public static string Percent(double pct)
        {
            if (IsMissing(pct)) return Unavailable;
            return Math.Round(Clamp(pct, 0, 100)).ToString("0", Inv) + "%";
        }

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        public static string Clock(double mhz)
        {
            if (IsMissing(mhz) || mhz <= 0) return Unavailable;
            return mhz >= 1000 ? (mhz / 1000).ToString("0.00", Inv) + " GHz" : Math.Round(mhz).ToString("0", Inv) + " MHz";
        }

        public static string Uptime(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalDays >= 1) return (int)t.TotalDays + "d " + t.Hours + "h " + t.Minutes + "m";
            if (t.TotalHours >= 1) return t.Hours + "h " + t.Minutes + "m " + t.Seconds + "s";
            return t.Minutes + "m " + t.Seconds + "s";
        }

        public static string Celsius(double? c) => c == null ? "Not available" : c.Value.ToString("0.#", Inv) + " °C";

        /// <summary>A "nice" upper limit for a chart axis (1, 2, 5 times a power of ten), at least <paramref name="floor"/>.</summary>
        public static double NiceCeiling(double max, double floor)
        {
            if (IsMissing(max) || max < floor) return floor;
            var p = Math.Pow(10, Math.Floor(Math.Log10(max)));
            var n = max / p;
            var f = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;
            return f * p;
        }
    }

    /// <summary>Speed from two readings of a cumulative total (bytes sent so far, for example).</summary>
    public static class Rates
    {
        /// <summary>Bytes per second. A counter that went backwards (reset or wrap) or a zero interval gives 0.</summary>
        public static double PerSecond(long previous, long current, double seconds)
        {
            if (seconds <= 0 || current < previous) return 0;
            return (current - previous) / seconds;
        }
    }

    public static class Thermal
    {
        /// <summary>ACPI reports tenths of Kelvin. Returns null for values that cannot be a real reading.</summary>
        public static double? DeciKelvinToCelsius(double tenthsOfKelvin)
        {
            if (IsBad(tenthsOfKelvin)) return null;
            var c = tenthsOfKelvin / 10.0 - 273.15;
            return Plausible(c);
        }

        /// <summary>The "Thermal Zone Information" counter reports whole Kelvin.</summary>
        public static double? KelvinToCelsius(double kelvin)
        {
            if (IsBad(kelvin)) return null;
            return Plausible(kelvin - 273.15);
        }

        private static bool IsBad(double v) => double.IsNaN(v) || double.IsInfinity(v) || v <= 0;
        private static double? Plausible(double c) => c < -20 || c > 150 ? (double?)null : Math.Round(c, 1);
    }
}
