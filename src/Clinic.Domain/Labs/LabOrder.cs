namespace Clinic.Domain.Labs;

/// <summary>A test that can be ordered. Replace the sample list with the laboratory's own before any real use.</summary>
public sealed class LabTest : Entity, IAudited
{
    public required string Name { get; init; }

    /// <summary>Null when the result is given in words.</summary>
    public string? Unit { get; init; }
    public decimal? Low { get; init; }
    public decimal? High { get; init; }

    /// <summary>Not a real test, and its range means nothing. Screens say so.</summary>
    public required bool IsSample { get; init; }
    public bool IsActive { get; set; } = true;
}

public enum LabPriority { Routine, Urgent }

public enum LabStatus { Ordered, Collected, Resulted, Reviewed, Released, Cancelled }

public enum LabFlag { NotChecked, InRange, Low, High }

/// <param name="Value">A number, compared with the test's range.</param>
/// <param name="Text">A result in words, or why there is no number. Never compared with a range.</param>
/// <param name="CorrectionReason">Needed when this replaces an earlier result, which is kept.</param>
public sealed record NewResult(LabOrderItem Item, LabTest Test, decimal? Value, string? Text, string? CorrectionReason);

/// <summary>Tests asked for together. It moves forward one step at a time, and every step is kept.</summary>
public sealed class LabOrder : Entity, IAudited, IPatientOwned, IVersioned
{
    public required Guid PatientId { get; init; }
    public required Guid SiteId { get; init; }
    public Guid? ConsultationId { get; init; }

    /// <summary>The doctor expected to act on the results. The order keeps the record open to them until they do.</summary>
    public required Guid ReviewerId { get; init; }
    public required LabPriority Priority { get; init; }
    public string? Reason { get; init; }
    public required DateTimeOffset OrderedAt { get; init; }
    public LabStatus Status { get; private set; } = LabStatus.Ordered;

    /// <summary>Changes with every step, so that the version does too.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint Version { get; init; }
    public List<LabOrderItem> Items { get; } = [];
    public List<LabStep> Steps { get; } = [];

    public static LabOrder Place(
        Guid id, Guid patientId, Guid siteId, Guid? consultationId, Guid reviewerId, LabPriority priority, string? reason, IEnumerable<LabTest> tests, Guid by, DateTimeOffset at)
    {
        var order = new LabOrder
        {
            Id = id, PatientId = patientId, SiteId = siteId, ConsultationId = consultationId, ReviewerId = reviewerId, Priority = priority, Reason = reason, OrderedAt = at,
        };
        order.Items.AddRange(tests.Select(t => new LabOrderItem { OrderId = id, PatientId = patientId, TestId = t.Id, Test = t.Name }));
        order.Record(LabStatus.Ordered, by, at, null);
        return order;
    }

    /// <returns>Why this is not allowed, or null once done. The same goes for every step below.</returns>
    public string? Collect(Guid by, DateTimeOffset at) => Move(LabStatus.Ordered, LabStatus.Collected, by, at, null);

    /// <summary>Results may arrive in parts. The order is ready to review when every test has one. Either all of these are taken or none.</summary>
    public string? Enter(IReadOnlyCollection<NewResult> results, Guid by, DateTimeOffset at)
    {
        if (Status is LabStatus.Ordered) return "Record that the sample was collected first.";
        if (Status is LabStatus.Cancelled) return "This order is cancelled.";
        foreach (var (item, test, value, text, reason) in results)
        {
            if (value is null == text is null) return $"{item.Test}: enter a number or a result in words, not both.";
            if (value is not null && test.Unit is null) return $"{item.Test} needs a result in words.";
            if (item.Current is not null && reason is null) return $"{item.Test} already has a result. Enter why it needs correcting.";
        }
        foreach (var (item, test, value, text, reason) in results)
        {
            var range = value is null ? null : test;
            item.Results.Add(new LabResult
            {
                ItemId = item.Id, PatientId = PatientId, Number = item.Results.Count + 1, Value = value, Text = text, Unit = range?.Unit, Low = range?.Low, High = range?.High,
                CorrectionReason = item.Current is null ? null : reason, EnteredBy = by, EnteredAt = at,
            });
        }
        UpdatedAt = at;
        // No doctor has seen a corrected result. So it must be reviewed again, and the patient cannot see it until then.
        if (Items.All(i => i.Current is not null)) Record(LabStatus.Resulted, by, at, null);
        return null;
    }

    public string? Review(string? comment, Guid by, DateTimeOffset at) => Move(LabStatus.Resulted, LabStatus.Reviewed, by, at, comment);

    /// <param name="message">Shown to the patient beside the results.</param>
    public string? Release(string? message, Guid by, DateTimeOffset at) => Move(LabStatus.Reviewed, LabStatus.Released, by, at, message);

    public string? Cancel(string reason, Guid by, DateTimeOffset at)
    {
        if (Status is not (LabStatus.Ordered or LabStatus.Collected)) return MovedOn;
        if (Items.Any(i => i.Current is not null)) return "Some results are already in. Enter in words why the others are missing.";
        Record(LabStatus.Cancelled, by, at, reason);
        return null;
    }

    private const string MovedOn = "This order has already moved on. Reload to see its current step.";

    private string? Move(LabStatus from, LabStatus to, Guid by, DateTimeOffset at, string? note)
    {
        if (Status != from) return MovedOn;
        Record(to, by, at, note);
        return null;
    }

    private void Record(LabStatus status, Guid by, DateTimeOffset at, string? note)
    {
        Steps.Add(new LabStep { OrderId = Id, PatientId = PatientId, Number = Steps.Count + 1, Status = status, By = by, At = at, Note = note });
        (Status, UpdatedAt) = (status, at);
    }
}

/// <summary>One test on an order. The name is copied, so later changes to the list do not alter it.</summary>
public sealed class LabOrderItem : Entity, IPatientOwned
{
    public required Guid OrderId { get; init; }
    public required Guid PatientId { get; init; }
    public required Guid TestId { get; init; }
    public required string Test { get; init; }
    public List<LabResult> Results { get; } = [];

    /// <summary>The latest result. Earlier ones were corrected.</summary>
    public LabResult? Current => Results.MaxBy(r => r.Number);
}

/// <summary>Never changed or deleted. A wrong one is followed by a corrected one. The range is stored as it was that day.</summary>
public sealed class LabResult : Entity, IAudited, IPatientOwned
{
    public required Guid ItemId { get; init; }
    public required Guid PatientId { get; init; }
    public required int Number { get; init; }
    public decimal? Value { get; init; }
    public string? Text { get; init; }
    public string? Unit { get; init; }
    public decimal? Low { get; init; }
    public decimal? High { get; init; }
    public string? CorrectionReason { get; init; }
    public required Guid EnteredBy { get; init; }
    public required DateTimeOffset EnteredAt { get; init; }

    /// <summary>The ends of the range are inside it.</summary>
    public LabFlag Flag => Value is not { } v || (Low is null && High is null) ? LabFlag.NotChecked : v < Low ? LabFlag.Low : v > High ? LabFlag.High : LabFlag.InRange;
}

/// <summary>Who moved the order on, when, and what they wrote. Never changed or deleted.</summary>
public sealed class LabStep : Entity, IPatientOwned
{
    public required Guid OrderId { get; init; }
    public required Guid PatientId { get; init; }
    public required int Number { get; init; }
    public required LabStatus Status { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
    public string? Note { get; init; }

    /// <summary>Whoever moves an order on can open the record until the end of that day. False when they did it under emergency access,
    /// which must end on time.</summary>
    public bool KeepsRecordOpen { get; set; } = true;
}
