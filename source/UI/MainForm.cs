using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using HardwareMonitor.Core;
using HardwareMonitor.Sys;
using WUH.Shared;

namespace HardwareMonitor.UI
{
    public sealed class MainForm : UtilityForm
    {
        private const int History = 60;

        private readonly StatusPanel _status;
        private readonly ChartGrid _charts;
        private readonly Panel _scroll;
        private readonly DetailView _details;
        private readonly CheckBox _top, _compact;
        private readonly Button _pause, _copy, _admin;
        private readonly Ring _cpu = new Ring(History), _mem = new Ring(History), _disk = new Ring(History), _down = new Ring(History), _up = new Ring(History);
        private Sampler _sampler;
        private Sample _last;
        private bool _paused;

        public MainForm() : base("Hardware Monitor", "Live CPU, memory, disk, graphics and network. Read-only.", 600)
        {
            _status = NewStatusPanel();
            _status.Margin = new Padding(0, 0, 0, S(10));
            _status.Show(StatusKind.Progress, "Starting…", "Setting up the Windows performance counters. This can take a few seconds.");
            Root.Controls.Add(_status);

            _charts = new ChartGrid(Theme, ContentWidth, S(230), UiScale) { Margin = new Padding(0, 0, 0, S(10)) };
            _charts.Series.Add(new ChartSeries { Title = "CPU", Color = Hex("#3B82F6"), Main = _cpu, FixedMax = 100 });
            _charts.Series.Add(new ChartSeries { Title = "Memory", Color = Hex("#22C55E"), Main = _mem, FixedMax = 100 });
            _charts.Series.Add(new ChartSeries { Title = "Disk", Color = Hex("#F59E0B"), Main = _disk, MinMax = 1024 * 1024 });
            _charts.Series.Add(new ChartSeries { Title = "Network (down / up)", Color = Hex("#A855F7"), Main = _down, Second = _up, MinMax = 100 * 1024 });
            Root.Controls.Add(_charts);

            _scroll = new Panel { Size = new Size(ContentWidth, S(300)), AutoScroll = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Surface, Margin = new Padding(0, 0, 0, S(10)) };
            _details = new DetailView(Theme, ContentWidth - S(4) - SystemInformation.VerticalScrollBarWidth, UiScale);
            _scroll.Controls.Add(_details);
            Root.Controls.Add(_scroll);

            var opts = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, S(10)) };
            _top = Option("Always on top"); _top.Margin = new Padding(0, 0, S(18), 0);
            _compact = Option("Compact (charts only)");
            _top.CheckedChanged += (s, e) => TopMost = _top.Checked;
            _compact.CheckedChanged += (s, e) => { _scroll.Visible = !_compact.Checked; };
            opts.Controls.Add(_top); opts.Controls.Add(_compact);
            Root.Controls.Add(opts);

            _pause = SecondaryButton("Pause", 90);
            _copy = PrimaryButton("Copy snapshot", 128); _copy.Enabled = false;
            _admin = SecondaryButton("Run as admin", 118);
            var close = SecondaryButton("Close", 80);
            _pause.Click += (s, e) => SetPaused(!_paused);
            _copy.Click += (s, e) => CopySnapshot();
            _admin.Click += (s, e) => AskAdmin();
            close.Click += (s, e) => Close();
            _admin.Visible = !Elevation.IsElevated;
            Root.Controls.Add(ButtonRow(close, _admin, _pause, _copy));
            Root.Controls.Add(FooterLabel("Version " + Version + "  ·  Read-only. Nothing is changed or sent anywhere, and no driver is installed. " +
                "Temperatures are only shown when Windows itself reports them."));
            CancelButton = close;
        }

        private static Color Hex(string h) => ColorTranslator.FromHtml(h);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Theme.IsDark)
            {
                try { SetWindowTheme(_scroll.Handle, "DarkMode_Explorer", null); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Environment.GetEnvironmentVariable("WUH_SAMPLE") != null) { ShowSampleData(); return; }
            _sampler = new Sampler();
            _sampler.Updated += s => { try { BeginInvoke(new Action(() => Apply(s))); } catch (InvalidOperationException) { } };
            _sampler.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _sampler?.Dispose();
            base.OnFormClosed(e);
        }

        private void ShowSampleData()
        {
            for (var i = 0; i < History; i++)
            {
                _cpu.Add(Samples.Cpu(i)); _mem.Add(Samples.Mem(i)); _disk.Add(Samples.Disk(i)); _down.Add(Samples.NetDown(i)); _up.Add(Samples.NetUp(i));
            }
            Apply(Samples.Example(DateTime.Now, History), false);
            var mode = Environment.GetEnvironmentVariable("WUH_SAMPLE"); // screenshots only
            if (mode == "bottom") _scroll.AutoScrollPosition = new Point(0, 100000);
            if (mode == "compact") _compact.Checked = true;
        }

        private void Apply(Sample s) => Apply(s, true);

        private void Apply(Sample s, bool record)
        {
            if (IsDisposed) return;
            _last = s;
            if (record)
            {
                _cpu.Add(s.CpuTotal); _mem.Add(s.MemUsedPct); _disk.Add(s.DiskTotalBps()); _down.Add(s.NetReceiveBps()); _up.Add(s.NetSendBps());
            }
            _charts.Series[0].Current = Format.Percent(s.CpuTotal) + (double.IsNaN(s.ClockMhz) ? "" : "  ·  " + Format.Clock(s.ClockMhz));
            _charts.Series[1].Current = Format.Percent(s.MemUsedPct);
            _charts.Series[2].Current = Format.Rate(s.DiskTotalBps());
            _charts.Series[3].Current = Format.Rate(s.NetReceiveBps()) + " / " + Format.Rate(s.NetSendBps());
            _charts.Invalidate();
            if (_scroll.Visible)
            {
                var pos = new Point(-_scroll.AutoScrollPosition.X, -_scroll.AutoScrollPosition.Y);
                _details.SetRows(Report.Rows(s));
                if (pos.Y > 0) _scroll.AutoScrollPosition = pos;
            }
            if (!_paused && _status.Visible)
            {
                if (_sampler != null && _sampler.MissingCounters.Count > 0)
                    _status.Show(StatusKind.Warning, "Some counters are unavailable on this PC.", "Missing: " + string.Join(", ", _sampler.MissingCounters) + ". The rest still works.");
                else
                    _status.Visible = false;
            }
            _copy.Enabled = true;
            _admin.Visible = !Elevation.IsElevated && s.Temps.Count == 0;
        }

        private void SetPaused(bool paused)
        {
            _paused = paused;
            if (_sampler != null) _sampler.Paused = paused;
            _pause.Text = paused ? "Resume" : "Pause";
            if (paused) { _status.Show(StatusKind.Info, "Paused.", "Nothing is being read. Select Resume to continue."); _status.Visible = true; }
            else _status.Visible = false;
        }

        private void CopySnapshot()
        {
            if (_last == null) return;
            try
            {
                Clipboard.SetText(Report.ToText(_last, DateTime.Now));
                _status.Show(StatusKind.Success, "Snapshot copied to the clipboard.", "It includes your disk and adapter names. Check it before sharing.");
            }
            catch (ExternalException) { _status.Show(StatusKind.Error, "Could not copy.", "Another program is using the clipboard. Try again."); }
            _status.Visible = true;
        }

        private void AskAdmin()
        {
            Elevation.OfferRestartElevated(this, "Hardware Monitor",
                "Some PCs only report their motherboard thermal zone to administrators. Hardware Monitor is still read-only and installs nothing.");
        }
    }
}

