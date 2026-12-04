using Demo2.Shared;

namespace Demo2.CarrierApi;

/// <summary>
/// The carrier's "database": an in-memory list of labels. Label numbers start at 901 so the screen matches the slides
/// (L-901, then L-902). Reset puts everything back.
/// </summary>
public sealed class LabelStore
{
    private readonly object _gate = new();
    private readonly List<Label> _labels = new();
    private readonly HashSet<string> _faultsFired = new();
    private int _next = 901;

    public Label Create(string orderId, string requestId)
    {
        lock (_gate)
        {
            var label = new Label($"L-{_next++}", orderId, requestId, DateTimeOffset.Now);
            _labels.Add(label);
            return label;
        }
    }

    /// <summary>True the first time a given fault is requested for an order; false afterwards, so each fault fires once.</summary>
    public bool TryFireFault(string orderId, string fault)
    {
        lock (_gate) return _faultsFired.Add($"{orderId}|{fault}");
    }

    public IReadOnlyList<Label> List(string? orderId)
    {
        lock (_gate)
        {
            return _labels
                .Where(l => string.IsNullOrEmpty(orderId) || l.OrderId == orderId)
                .ToList();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _labels.Clear();
            _faultsFired.Clear();
            _next = 901;
        }
    }
}
