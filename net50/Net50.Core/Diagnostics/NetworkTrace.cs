using System.Collections.Generic;

namespace Net50.Diagnostics;

public sealed class NetworkTrace
{
    private readonly List<TraceEntry> _entries = new();

    public IReadOnlyList<TraceEntry> Entries => _entries;

    public void Add(TraceEntry entry) => _entries.Add(entry);
    public void Clear() => _entries.Clear();
}
