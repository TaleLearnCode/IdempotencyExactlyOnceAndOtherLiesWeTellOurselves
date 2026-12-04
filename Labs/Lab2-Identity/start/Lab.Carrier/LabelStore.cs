using Lab.Shared;

namespace Lab.Carrier;

/// <summary>
/// The carrier's "database": an in-memory list of labels. Label numbers start at 901 so the screen matches the slides
/// (L-901, then L-902). Reset puts everything back.
///
/// The carrier honours an Idempotency-Key: a request that carries a key it has seen before gets the ORIGINAL label back
/// instead of a new one. A request without a key always creates a new label, which is how v0 and v1 call it.
/// </summary>
public sealed class LabelStore
{
    private readonly object _gate = new();
    private readonly List<Label> _labels = new();
    private readonly Dictionary<string, Label> _byKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> _armedFaults = new(StringComparer.Ordinal);
    private int _next = 901;

    /// <summary>Creates a label, or returns the one already created for this key (Replayed = true).</summary>
    public (Label Label, bool Replayed) CreateOrGet(string orderId, string? requestId, string? idempotencyKey)
    {
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(idempotencyKey) && _byKey.TryGetValue(idempotencyKey, out var existing))
            {
                return (Copy(existing), true);
            }

            var label = new Label
            {
                LabelId = $"L-{_next++}", OrderId = orderId, RequestId = requestId,
                IdempotencyKey = string.IsNullOrEmpty(idempotencyKey) ? null : idempotencyKey,
                Status = "Active", CreatedAt = DateTimeOffset.Now
            };
            _labels.Add(label);
            if (!string.IsNullOrEmpty(idempotencyKey)) _byKey[idempotencyKey] = label;
            return (Copy(label), false);
        }
    }

    /// <summary>Creates labels directly, for the Lab 4 incident (the damage that already happened).</summary>
    public IReadOnlyList<Label> Seed(string orderId, int count)
    {
        lock (_gate)
        {
            var created = new List<Label>();
            for (var i = 0; i < count; i++)
            {
                var label = new Label { LabelId = $"L-{_next++}", OrderId = orderId, Status = "Active", CreatedAt = DateTimeOffset.Now };
                _labels.Add(label);
                created.Add(Copy(label));
            }
            return created;
        }
    }

    /// <summary>Cancels a label. Returns null if it does not exist; AlreadyCancelled is true if nothing changed.</summary>
    public (Label? Label, bool AlreadyCancelled) Cancel(string labelId)
    {
        lock (_gate)
        {
            var label = _labels.FirstOrDefault(l => l.LabelId == labelId);
            if (label is null) return (null, false);
            if (label.Status == "Cancelled") return (Copy(label), true);

            label.Status = "Cancelled";
            label.CancelledAt = DateTimeOffset.Now;
            return (Copy(label), false);
        }
    }

    /// <summary>Arms a fault for the next label request for an order. It fires once.</summary>
    public void ArmFault(string orderId, string fault)
    {
        lock (_gate) _armedFaults.Add($"{orderId}|{fault}");
    }

    /// <summary>True (once) if the fault was armed for this order.</summary>
    public bool TryConsumeFault(string orderId, string fault)
    {
        lock (_gate) return _armedFaults.Remove($"{orderId}|{fault}");
    }

    public IReadOnlyList<Label> List(string? orderId)
    {
        lock (_gate)
        {
            return _labels
                .Where(l => string.IsNullOrEmpty(orderId) || l.OrderId == orderId)
                .Select(Copy)
                .ToList();
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _labels.Clear();
            _byKey.Clear();
            _armedFaults.Clear();
            _next = 901;
        }
    }

    private static Label Copy(Label l) => new()
    {
        LabelId = l.LabelId, OrderId = l.OrderId, RequestId = l.RequestId, IdempotencyKey = l.IdempotencyKey,
        Status = l.Status, CreatedAt = l.CreatedAt, CancelledAt = l.CancelledAt
    };
}
