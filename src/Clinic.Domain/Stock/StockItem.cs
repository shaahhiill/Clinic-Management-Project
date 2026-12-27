namespace Clinic.Domain.Stock;

/// <summary>A medicine that a site keeps, how it is counted, and when to order more.</summary>
public sealed class StockItem : Entity, IAudited, IVersioned
{
    /// <summary>Batches this close to their last day are shown as expiring soon, unless the organisation has chosen something else.</summary>
    public const int ExpiringDays = 60;
    public const int MostAllowed = 1_000_000;

    public required Guid SiteId { get; init; }
    public required Guid MedicationId { get; init; }

    /// <summary>What one means, such as "tablets" or "inhalers". It never changes, because every quantity depends on it.</summary>
    public required string Unit { get; init; }
    public required int ReorderAt { get; set; }
    public uint Version { get; init; }
    public List<StockBatch> Batches { get; } = [];

    /// <summary>Expired stock does not count.</summary>
    public int Usable(DateOnly today) => Batches.Where(b => !b.IsExpired(today)).Sum(b => b.Quantity);

    public bool IsLow(DateOnly today) => Usable(today) <= ReorderAt;

    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? Receive(Guid movementId, string number, DateOnly expiresOn, int quantity, string reason, Guid by, DateTimeOffset at)
    {
        if (expiresOn < ClinicTime.Date(at)) return "This batch has already expired. Check the date, and send it back if it is right.";
        var batch = Batches.Find(b => string.Equals(b.Number, number, StringComparison.OrdinalIgnoreCase));
        if (batch is not null && batch.ExpiresOn != expiresOn) return $"Batch {batch.Number} is already here with another expiry date. Check both.";
        if (batch is null) Batches.Add(batch = new StockBatch { ItemId = Id, Number = number, ExpiresOn = expiresOn });
        return batch.Move(movementId, MovementType.Received, quantity, reason, by, at);
    }
}

public enum MovementType { Received, Issued, Disposed, Counted }

public sealed class StockBatch : Entity, IVersioned
{
    public required Guid ItemId { get; init; }
    public required string Number { get; init; }

    /// <summary>The last day it may be used.</summary>
    public required DateOnly ExpiresOn { get; init; }

    /// <summary>Always the sum of the movements. The database checks this.</summary>
    public int Quantity { get; private set; }
    public uint Version { get; init; }
    public List<StockMovement> Movements { get; } = [];

    public bool IsExpired(DateOnly today) => ExpiresOn < today;

    public bool IsExpiringSoon(DateOnly today, int days) => !IsExpired(today) && ExpiresOn <= today.AddDays(days);

    /// <summary>The only way to change the quantity.</summary>
    /// <param name="quantity">How many came or went. For a count, how many are really there.</param>
    /// <param name="prescriptionId">Set when it was given to a patient.</param>
    /// <returns>Why this is not allowed, or null once done.</returns>
    public string? Move(Guid id, MovementType type, int quantity, string reason, Guid by, DateTimeOffset at, Guid? prescriptionId = null)
    {
        if (type is MovementType.Issued && IsExpired(ClinicTime.Date(at))) return $"Batch {Number} has expired. It can only be disposed of.";
        if (quantity < 0 || (quantity == 0 && type is not MovementType.Counted)) return "Enter how many.";
        var change = type switch { MovementType.Received => quantity, MovementType.Counted => quantity - Quantity, _ => -quantity };
        if (Quantity + change < 0) return $"Only {Quantity} are left in batch {Number}.";
        if (Quantity + change > StockItem.MostAllowed) return "That is more than can be recorded. Check the number.";
        Quantity += change;
        Movements.Add(new StockMovement
        {
            Id = id, BatchId = Id, Type = type, Change = change, Balance = Quantity, Reason = reason, PrescriptionId = prescriptionId, By = by, At = at,
        });
        return null;
    }
}

/// <summary>Never changed or deleted. A mistake is put right by another movement.</summary>
public sealed class StockMovement : Entity, IAudited
{
    public required Guid BatchId { get; init; }
    public required MovementType Type { get; init; }
    public required int Change { get; init; }

    /// <summary>What was left afterwards.</summary>
    public required int Balance { get; init; }
    public required string Reason { get; init; }
    public Guid? PrescriptionId { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
}
