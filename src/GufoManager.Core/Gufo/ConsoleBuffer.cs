using System.Text;

namespace GufoManager.Core.Gufo;

/// <summary>
/// Turns console output into display text. Progress bars redraw their line with a carriage
/// return; only the latest state of such a line is kept. Old lines are dropped past a limit.
/// </summary>
public sealed class ConsoleBuffer
{
    private readonly List<string> _lines = new();
    private readonly StringBuilder _current = new();
    private readonly int _maxLines;
    private bool _pendingCr;

    public ConsoleBuffer(int maxLines = 2000) => _maxLines = maxLines;

    public void Append(string text)
    {
        foreach (var ch in text)
        {
            if (ch == '\r') { _pendingCr = true; continue; }
            if (ch == '\n')
            {
                _pendingCr = false;
                _lines.Add(_current.ToString());
                _current.Clear();
                if (_lines.Count > _maxLines) _lines.RemoveRange(0, _lines.Count - _maxLines);
                continue;
            }
            if (_pendingCr) { _current.Clear(); _pendingCr = false; }
            _current.Append(ch);
        }
    }

    public void AppendLine(string line) => Append(line + "\n");

    public void Clear() { _lines.Clear(); _current.Clear(); _pendingCr = false; }

    public string Text
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var l in _lines) sb.Append(l).Append("\r\n");
            sb.Append(_current);
            return sb.ToString();
        }
    }

    /// <summary>The last line with text, e.g. the current progress line.</summary>
    public string LastLine =>
        _current.Length > 0 ? _current.ToString() : _lines.LastOrDefault(l => l.Trim().Length > 0) ?? "";
}
