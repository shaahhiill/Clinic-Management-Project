namespace Clinic.Domain;

/// <summary>Base for records with a random, unguessable ID that is safe to put in a URL.</summary>
public abstract class Entity
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

/// <summary>Every insert, update and delete of these records is written to the audit log automatically.</summary>
public interface IAudited
{
    Guid Id { get; }
}

/// <summary>Belongs to one patient, so audit events can be traced to that patient.</summary>
public interface IPatientOwned
{
    Guid PatientId { get; }
}

/// <summary>An edit must say which version it was based on, so one person cannot silently overwrite another.</summary>
public interface IVersioned
{
    uint Version { get; }
}
