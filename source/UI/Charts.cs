using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using HardwareMonitor.Core;
using WUH.Shared;

namespace HardwareMonitor.UI
{
    public sealed class ChartSeries
    {
        public string Title;
        public string Current = "…";
        public Color Color;
        public Ring Main, Second;       // Second is optional (network upload)
        public double FixedMax;         // 100 for percentages; 0 = scale automatically
        public double MinMax = 1;       // smallest automatic scale
    }

    /// <summary>Four small line charts (last 60 s) drawn with GDI+ in a 2x2 grid.</summary>
    public sealed class ChartGrid : Control
    {
        private readonly Theme _theme;
        private readonly float _scale;
        private readonly Font _title, _value;
        public List<ChartSeries> Series { get; } = new List<ChartSeries>();

        public ChartGrid(Theme theme, int width, int height, float scale)
        {
            _theme = theme; _scale = scale;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Size = new Size(width, height);
            _title = new Font("Segoe UI Semibold", 8.75f);
            _value = new Font("Segoe UI", 8.75f);
            AccessibleName = "Live charts, last 60 seconds";
            AccessibleRole = AccessibleRole.Graphic;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_theme.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var gap = (int)(8 * _scale);
            var w = (Width - gap) / 2;
            var h = (Height - gap) / 2;
            for (var i = 0; i < Series.Count && i < 4; i++)
                Draw(g, Series[i], new Rectangle((i % 2) * (w + gap), (i / 2) * (h + gap), w, h));
        }

        private void Draw(Graphics g, ChartSeries s, Rectangle r)
        {
            using (var back = new SolidBrush(_theme.Surface)) g.FillRectangle(back, r);
            using (var border = new Pen(_theme.Border)) g.DrawRectangle(border, r.X, r.Y, r.Width - 1, r.Height - 1);
            var pad = (int)(8 * _scale);
            var head = (int)(20 * _scale);
            using (var text = new SolidBrush(_theme.Text)) g.DrawString(s.Title, _title, text, r.X + pad, r.Y + (int)(4 * _scale));
            using (var muted = new SolidBrush(_theme.MutedText))
            {
                var size = g.MeasureString(s.Current, _value);
                g.DrawString(s.Current, _value, muted, r.Right - pad - size.Width, r.Y + (int)(4 * _scale));
            }
            var plot = new Rectangle(r.X + pad, r.Y + head + (int)(2 * _scale), r.Width - 2 * pad, r.Height - head - pad - (int)(2 * _scale));
            if (plot.Width < 10 || plot.Height < 10) return;
            using (var grid = new Pen(Color.FromArgb(70, _theme.Border)))
            {
                g.DrawLine(grid, plot.Left, plot.Top + plot.Height / 2, plot.Right, plot.Top + plot.Height / 2);
                g.DrawLine(grid, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            }
            var max = s.FixedMax > 0 ? s.FixedMax : Format.NiceCeiling(Math.Max(s.Main.Max(), s.Second == null ? 0 : s.Second.Max()), s.MinMax);
            DrawLine(g, s.Main, plot, max, s.Color, true);
            if (s.Second != null) DrawLine(g, s.Second, plot, max, Color.FromArgb(200, Lighten(s.Color)), false);
        }

        private static Color Lighten(Color c) => Color.FromArgb(Math.Min(255, c.R + 70), Math.Min(255, c.G + 70), Math.Min(255, c.B + 70));

        private void DrawLine(Graphics g, Ring ring, Rectangle plot, double max, Color color, bool fill)
        {
            var data = ring.ToArray();
            if (data.Length < 2) return;
            var step = plot.Width / (double)(ring.Capacity - 1);
            var pts = new List<PointF>();
            var x0 = plot.Right - (data.Length - 1) * step;
            for (var i = 0; i < data.Length; i++)
            {
                var v = double.IsNaN(data[i]) ? 0 : Format.Clamp(data[i] / max, 0, 1);
                pts.Add(new PointF((float)(x0 + i * step), (float)(plot.Bottom - v * plot.Height)));
            }
            if (fill)
            {
                var poly = new List<PointF>(pts) { new PointF(pts[pts.Count - 1].X, plot.Bottom), new PointF(pts[0].X, plot.Bottom) };
                using (var b = new SolidBrush(Color.FromArgb(48, color))) g.FillPolygon(b, poly.ToArray());
            }
            using (var pen = new Pen(color, 1.75f * _scale) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts.ToArray());
        }
    }

    /// <summary>The readings list, painted directly so updating every second never re-lays-out controls.</summary>
    public sealed class DetailView : Control
    {
        private readonly Theme _theme;
        private readonly float _scale;
        private readonly Font _normal, _head, _note;
        private List<Row> _rows = new List<Row>();
        private readonly int _lineHeight, _labelWidth;

        public DetailView(Theme theme, int width, float scale)
        {
            _theme = theme; _scale = scale;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            _normal = new Font("Segoe UI", 9.25f);
            _head = new Font("Segoe UI Semibold", 10.5f);
            _note = new Font("Segoe UI", 8.25f);
            _lineHeight = (int)(20 * scale);
            _labelWidth = (int)(150 * scale);
            Width = width;
            AccessibleName = "Hardware readings";
            AccessibleRole = AccessibleRole.Table;
        }

        public void SetRows(List<Row> rows)
        {
            _rows = rows;
            var h = (int)(8 * _scale);
            using (var g = CreateGraphics())
                foreach (var r in rows) h += RowHeight(g, r);
            Height = h + (int)(8 * _scale);
            Invalidate();
        }

        private int RowHeight(Graphics g, Row r)
        {
            if (r.Kind == RowKind.Heading) return _lineHeight + (int)(14 * _scale);
            if (r.Kind == RowKind.Note) return (int)Math.Ceiling(g.MeasureString(r.Label, _note, Width - (int)(24 * _scale)).Height) + (int)(4 * _scale);
            return _lineHeight;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_theme.Surface);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var x = (int)(12 * _scale);
            var y = (int)(8 * _scale);
            var barW = (int)(70 * _scale);
            using (var text = new SolidBrush(_theme.Text))
            using (var muted = new SolidBrush(_theme.MutedText))
            using (var primary = new SolidBrush(_theme.Primary))
            using (var barBack = new SolidBrush(_theme.Border))
            {
                foreach (var r in _rows)
                {
                    var h = RowHeight(g, r);
                    if (r.Kind == RowKind.Heading) g.DrawString(r.Label, _head, primary, x, y + (int)(12 * _scale));
                    else if (r.Kind == RowKind.Note) g.DrawString(r.Label, _note, muted, new RectangleF(x, y, Width - 2 * x, h));
                    else
                    {
                        g.DrawString(r.Label ?? "", _normal, muted, new RectangleF(x, y, _labelWidth - 4, _lineHeight), NoWrap);
                        var hasBar = !double.IsNaN(r.Fraction);
                        var valueW = Width - x - _labelWidth - x - (hasBar ? barW + (int)(8 * _scale) : 0);
                        var unavailable = r.Value != null && r.Value.StartsWith(Format.Unavailable);
                        g.DrawString(r.Value ?? "", _normal, unavailable ? muted : text, new RectangleF(x + _labelWidth, y, valueW, _lineHeight), NoWrap);
                        if (hasBar)
                        {
                            var bx = Width - x - barW; var by = y + _lineHeight / 2 - (int)(3 * _scale);
                            g.FillRectangle(barBack, bx, by, barW, (int)(6 * _scale));
                            g.FillRectangle(primary, bx, by, (int)(barW * Format.Clamp(r.Fraction, 0, 1)), (int)(6 * _scale));
                        }
                    }
                    y += h;
                }
            }
        }

        private static readonly StringFormat NoWrap = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
    }
}

