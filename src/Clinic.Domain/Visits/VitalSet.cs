namespace Clinic.Domain.Visits;

/// <summary>Never edited. A wrong set is withdrawn with a reason, stays in the record, and is taken again.</summary>
public sealed class VitalSet : Entity, IAudited, IPatientOwned, IVersioned
{
    public required Guid PatientId { get; init; }
    public Guid? AppointmentId { get; init; }
    public int? Systolic { get; init; }
    public int? Diastolic { get; init; }
    public int? Pulse { get; init; }
    public decimal? Temperature { get; init; }
    public int? BreathingRate { get; init; }
    public int? OxygenSaturation { get; init; }
    public decimal? WeightKg { get; init; }
    public decimal? HeightCm { get; init; }
    public required Guid TakenBy { get; init; }
    public required DateTimeOffset TakenAt { get; init; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    public Guid? WithdrawnBy { get; set; }
    public string? WithdrawnReason { get; set; }
    public uint Version { get; init; }
}

/// <summary>The widest values that could be real. They only catch typing errors. They say nothing about what is normal
/// or safe, and must not be used for that.</summary>
public static class PossibleVitals
{
    public static readonly IReadOnlyDictionary<string, (decimal Min, decimal Max)> Limits = new Dictionary<string, (decimal, decimal)>
    {
        [nameof(VitalSet.Systolic)] = (30, 350),
        [nameof(VitalSet.Diastolic)] = (10, 250),
        [nameof(VitalSet.Pulse)] = (10, 350),
        [nameof(VitalSet.Temperature)] = (20, 46),
        [nameof(VitalSet.BreathingRate)] = (1, 120),
        [nameof(VitalSet.OxygenSaturation)] = (20, 100),
        [nameof(VitalSet.WeightKg)] = (0.2m, 650),
        [nameof(VitalSet.HeightCm)] = (20, 280),
    };

    /// <summary>The message for a value that must be a typing error, or null.</summary>
    public static string? Problem(string field, decimal? value) =>
        value is { } v && Limits[field] is var (min, max) && (v < min || v > max) ? $"Check this. It must be between {min:0.##} and {max:0.##}." : null;
}
