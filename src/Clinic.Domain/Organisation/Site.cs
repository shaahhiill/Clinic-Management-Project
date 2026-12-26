namespace Clinic.Domain.Organisation;

public sealed class Site : Entity, IAudited, IVersioned
{
    public required string Name { get; set; }
    public required string Address { get; set; }
    public required string Phone { get; set; }
    public bool IsActive { get; set; } = true;
    public uint Version { get; init; }
    public List<Room> Rooms { get; } = [];
}

public enum RoomType { Consulting, Treatment, Other }

public sealed class Room : Entity, IAudited, IVersioned
{
    public required Guid SiteId { get; init; }
    public required string Name { get; set; }
    public required RoomType Type { get; set; }
    public bool IsActive { get; set; } = true;
    public uint Version { get; init; }
}

/// <summary>Staff see operational information only for the sites they are assigned to.</summary>
public sealed class StaffSite : Entity, IAudited
{
    public required Guid UserId { get; init; }
    public required Guid SiteId { get; init; }
}
