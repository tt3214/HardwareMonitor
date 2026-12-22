using System;

namespace HardwareMonitor.Core
{
    /// <summary>Fixed-size history for the charts: keeps the newest <c>Capacity</c> values.</summary>
    public sealed class Ring
    {
        private readonly double[] _data;
        private int _next;
        public int Count { get; private set; }
        public int Capacity => _data.Length;

        public Ring(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            _data = new double[capacity];
        }

        public void Add(double value)
        {
            _data[_next] = value;
            _next = (_next + 1) % _data.Length;
            if (Count < _data.Length) Count++;
        }

        /// <summary>Oldest first.</summary>
        public double[] ToArray()
        {
            var r = new double[Count];
            var start = Count < _data.Length ? 0 : _next;
            for (var i = 0; i < Count; i++) r[i] = _data[(start + i) % _data.Length];
            return r;
        }

        public double Max()
        {
            var m = 0.0;
            for (var i = 0; i < Count; i++) if (!double.IsNaN(_data[i]) && _data[i] > m) m = _data[i];
            return m;
        }
    }
}
