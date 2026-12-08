using System;
using System.Collections.Generic;

namespace Xpo.Feedback
{
    /// <summary>
    /// Limits automatic error reports: the same error at most once per window, and at most
    /// <c>maxPerWindow</c> reports in total. An exception thrown every frame would otherwise
    /// send 60 reports a second and exhaust the key's rate limit.
    /// </summary>
    internal sealed class ReportThrottle
    {
        private readonly int _maxPerWindow;
        private readonly TimeSpan _window;
        private readonly Dictionary<string, DateTimeOffset> _lastSeen = new Dictionary<string, DateTimeOffset>();
        private readonly Queue<DateTimeOffset> _sent = new Queue<DateTimeOffset>();
        private readonly object _lock = new object();

        public ReportThrottle(int maxPerWindow, TimeSpan window)
        {
            _maxPerWindow = Math.Max(0, maxPerWindow);
            _window = window;
        }

        public bool Allow(string signature, DateTimeOffset now)
        {
            lock (_lock)
            {
                while (_sent.Count > 0 && now - _sent.Peek() >= _window) _sent.Dequeue();
                if (_sent.Count >= _maxPerWindow) return false;
                if (_lastSeen.TryGetValue(signature, out var last) && now - last < _window) return false;
                if (_lastSeen.Count > 1000) _lastSeen.Clear();
                _lastSeen[signature] = now;
                _sent.Enqueue(now);
                return true;
            }
        }
    }
}
