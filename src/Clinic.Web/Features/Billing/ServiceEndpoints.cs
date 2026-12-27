using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Billing;

/// <param name="VatPercent">Null when exempt.</param>
public sealed record ServiceResponse(Guid Id, string Code, string Name, decimal Price, decimal? VatPercent, bool IsActive, uint Version);

public sealed record ServiceRequest(
    [property: Required(ErrorMessage = "Enter a code."), MaxLength(20)] string Code,
    [property: Required(ErrorMessage = "Enter a name."), MaxLength(120)] string Name,
    decimal Price, decimal? VatPercent, bool IsActive, uint Version) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Price is < 0 or > 100_000 || Price != Money.Round(Price)) yield return new("Enter a price in pounds and pence, up to £100,000.", [nameof(Price)]);
        if (VatPercent is < 0 or > 100 || VatPercent is { } v && v != Money.Round(v)) yield return new("Choose a VAT rate.", [nameof(VatPercent)]);
    }
}

public static class ServiceEndpoints
{
    public static void MapServices(this IEndpointRouteBuilder app)
    {
        var services = app.MapGroup("/api/services").WithTags("Billing");
        services.MapGet("", async (ClinicDb db, CancellationToken ct) => TypedResults.Ok(await db.Services.OrderByDescending(s => s.IsActive).ThenBy(s => s.Name)
            .Select(s => new ServiceResponse(s.Id, s.Code, s.Name, s.Price, s.VatPercent, s.IsActive, s.Version)).ToListAsync(ct))).Requires(Permission.ServicesRead);
        services.MapPost("", Add).Requires(Permission.ServicesWrite);
        services.MapPut("/{id:guid}", Edit).Requires(Permission.ServicesWrite);
    }

    private static async Task<Ok<Guid>> Add(ServiceRequest request, ClinicDb db, CancellationToken ct)
    {
        var service = new Service
        {
            Code = Code(request), Name = request.Name.Trim(), Price = request.Price, VatPercent = request.VatPercent, IsActive = request.IsActive,
        };
        db.Add(service);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(service.Id);
    }

    private static async Task<Results<NoContent, NotFound>> Edit(Guid id, ServiceRequest request, ClinicDb db, CancellationToken ct)
    {
        if (await db.Services.FindAsync([id], ct) is not { } service) return TypedResults.NotFound();
        db.Expect(service, request.Version);
        (service.Code, service.Name, service.Price, service.VatPercent, service.IsActive) =
            (Code(request), request.Name.Trim(), request.Price, request.VatPercent, request.IsActive);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static string Code(ServiceRequest request) => request.Code.Trim().ToUpperInvariant();
}
