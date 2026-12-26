using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Organisation;

public sealed record RoomResponse(Guid Id, string Name, RoomType Type, bool IsActive, uint Version);

public sealed record SiteResponse(
    Guid Id, string Name, string Address, string Phone, bool IsActive, uint Version, IReadOnlyList<RoomResponse> Rooms);

/// <param name="Version">The version being edited. Ignored when adding.</param>
public sealed record SiteRequest(
    [property: Required(ErrorMessage = "Enter a name."), MaxLength(100)] string Name,
    [property: Required(ErrorMessage = "Enter an address."), MaxLength(300)] string Address,
    [property: Required(ErrorMessage = "Enter a phone number."), MaxLength(30)] string Phone,
    bool IsActive, uint Version);

public sealed record RoomRequest(
    [property: Required(ErrorMessage = "Enter a name."), MaxLength(60)] string Name,
    RoomType Type, bool IsActive, uint Version);

public static class SiteEndpoints
{
    public static void MapSites(this IEndpointRouteBuilder app)
    {
        var sites = app.MapGroup("/api/sites").WithTags("Sites");
        sites.MapGet("", List).Requires(Permission.OrganisationRead);
        sites.MapPost("", Add).Requires(Permission.OrganisationWrite);
        sites.MapPut("/{id:guid}", Edit).Requires(Permission.OrganisationWrite);
        sites.MapPost("/{id:guid}/rooms", AddRoom).Requires(Permission.OrganisationWrite);
        app.MapPut("/api/rooms/{id:guid}", EditRoom).WithTags("Sites").Requires(Permission.OrganisationWrite);
    }

    private static async Task<Ok<List<SiteResponse>>> List(ClinicDb db, CurrentUser current, CancellationToken ct) =>
        TypedResults.Ok(await db.SitesFor(current).OrderByDescending(s => s.IsActive).ThenBy(s => s.Name)
            .Select(s => new SiteResponse(s.Id, s.Name, s.Address, s.Phone, s.IsActive, s.Version,
                s.Rooms.OrderBy(r => r.Name).Select(r => new RoomResponse(r.Id, r.Name, r.Type, r.IsActive, r.Version)).ToList()))
            .ToListAsync(ct));

    private static async Task<Ok<Guid>> Add(SiteRequest request, ClinicDb db, CancellationToken ct)
    {
        var site = new Site
        {
            Name = request.Name.Trim(), Address = request.Address.Trim(), Phone = request.Phone.Trim(), IsActive = request.IsActive,
        };
        db.Add(site);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(site.Id);
    }

    private static async Task<Results<NoContent, NotFound>> Edit(Guid id, SiteRequest request, ClinicDb db, CancellationToken ct)
    {
        if (await db.Sites.FindAsync([id], ct) is not { } site) return TypedResults.NotFound();
        db.Expect(site, request.Version);
        (site.Name, site.Address, site.Phone, site.IsActive) =
            (request.Name.Trim(), request.Address.Trim(), request.Phone.Trim(), request.IsActive);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<Guid>, NotFound>> AddRoom(Guid id, RoomRequest request, ClinicDb db, CancellationToken ct)
    {
        if (!await db.Sites.AnyAsync(s => s.Id == id, ct)) return TypedResults.NotFound();
        var room = new Room { SiteId = id, Name = request.Name.Trim(), Type = request.Type, IsActive = request.IsActive };
        db.Add(room);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(room.Id);
    }

    private static async Task<Results<NoContent, NotFound>> EditRoom(Guid id, RoomRequest request, ClinicDb db, CancellationToken ct)
    {
        if (await db.Rooms.FindAsync([id], ct) is not { } room) return TypedResults.NotFound();
        db.Expect(room, request.Version);
        (room.Name, room.Type, room.IsActive) = (request.Name.Trim(), request.Type, request.IsActive);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
