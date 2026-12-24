using System.Text;

namespace Torch2.Manager.Terminal;

/// <summary>Puts lines together from input that arrives in pieces.</summary>
internal sealed class LineBuffer(Action<string> onLine)
{
    // Nobody types this much. It keeps a pipe without line ends from filling the memory.
    private const int MaxLength = 1024;

    private readonly List<byte> _line = [];

    public void Add(ReadOnlySpan<byte> input)
    {
        foreach (var value in input)
        {
            if (value == '\n')
            {
                var line = Encoding.UTF8.GetString([.. _line]).TrimEnd('\r');
                _line.Clear();
                onLine(line);
            }
            else if (_line.Count < MaxLength)
            {
                _line.Add(value);
            }
        }
    }
}
