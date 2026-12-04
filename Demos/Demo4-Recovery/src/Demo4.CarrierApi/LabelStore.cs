using Demo4.Shared;

namespace Demo4.CarrierApi;

/// <summary>
/// The carrier's "database": labels in memory, each Active or Cancelled. Numbers start at 901 so the screen matches the slides.
/// Cancelling is naturally idempotent: cancelling a label that is already cancelled changes nothing.
/// </summary>
public sealed class LabelStore
{
    private readonly object _gate = new();
    private readonly List<Label> _labels = new();
    private int _next = 901;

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
            _next = 901;
        }
    }

    private static Label Copy(Label l) => new()
    {
        LabelId = l.LabelId, OrderId = l.OrderId, Status = l.Status, CreatedAt = l.CreatedAt, CancelledAt = l.CancelledAt
    };
}
