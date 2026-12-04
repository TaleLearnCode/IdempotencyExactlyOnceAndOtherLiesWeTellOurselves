using Demo3.Shared;

namespace Demo3.CarrierApi;

/// <summary>
/// The carrier's "database": labels in memory. Numbers start at 901 so the screen matches the slides.
/// Unlike Demo 2's carrier, this one honours an Idempotency-Key: the same key always returns the original label.
/// </summary>
public sealed class LabelStore
{
    private readonly object _gate = new();
    private readonly List<Label> _labels = new();
    private readonly Dictionary<string, Label> _byKey = new(StringComparer.Ordinal);
    private int _next = 901;

    /// <summary>Creates a label, or returns the one already created for this key (Replayed = true).</summary>
    public (Label Label, bool Replayed) CreateOrGet(string orderId, string? idempotencyKey)
    {
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(idempotencyKey) && _byKey.TryGetValue(idempotencyKey, out var existing))
            {
                return (existing, true);
            }

            var label = new Label($"L-{_next++}", orderId, idempotencyKey ?? string.Empty, DateTimeOffset.Now);
            _labels.Add(label);
            if (!string.IsNullOrEmpty(idempotencyKey)) _byKey[idempotencyKey] = label;
            return (label, false);
        }
    }

    public IReadOnlyList<Label> List(string? orderId)
    {
        lock (_gate)
        {
            return _labels.Where(l => string.IsNullOrEmpty(orderId) || l.OrderId == orderId).ToList();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _labels.Clear();
            _byKey.Clear();
            _next = 901;
        }
    }
}
