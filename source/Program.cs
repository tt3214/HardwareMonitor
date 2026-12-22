using System;
using HardwareMonitor.UI;
using WUH.Shared;

namespace HardwareMonitor
{
    internal static class Program
    {
        [STAThread]
        private static void Main() => UtilityForm.RunApp("Hardware Monitor", () => new MainForm());
    }
}
