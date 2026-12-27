using System.ComponentModel.DataAnnotations;
using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Clinic.Web.Data;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Administration;

/// <summary>The limits stop a slip of the keyboard from opening records for years or closing them to those who need them.</summary>
public sealed record SettingsModel(
    [property: Required(ErrorMessage = "Enter a name."), MaxLength(60)] string OrganisationName,
    [property: Range(0, 14, ErrorMessage = "Choose between 0 and 14 days.")] int BookingDaysBefore,
    [property: Range(1, 90, ErrorMessage = "Choose between 1 and 90 days.")] int BookingDaysAfter,
    [property: Range(1, 12, ErrorMessage = "Choose between 1 and 12 hours.")] int EmergencyHours,
    [property: Range(1, 30, ErrorMessage = "Choose between 1 and 30 days.")] int FollowUpDaysAhead,
    [property: Range(0, 90, ErrorMessage = "Choose between 0 and 90 days.")] int InvoiceDaysToPay,
    [property: Range(7, 180, ErrorMessage = "Choose between 7 and 180 days.")] int StockExpiringDays,
    [property: Range(4, 168, ErrorMessage = "Choose between 4 hours and 7 days, which is 168 hours.")] int ReminderHoursBefore,
    uint Version);

public static class SettingsEndpoints
{
    public static void MapSettings(this IEndpointRouteBuilder app)
    {
        var settings = app.MapGroup("/api/settings").WithTags("Administration");
        settings.MapGet("", (CurrentUser current) => TypedResults.Ok(Show(current.Settings))).Requires(Permission.SettingsManage);
        settings.MapPut("", Save).Requires(Permission.SettingsManage);
    }

    private static SettingsModel Show(Settings s) => new(
        s.OrganisationName, s.BookingDaysBefore, s.BookingDaysAfter, s.EmergencyHours, s.FollowUpDaysAhead, s.InvoiceDaysToPay, s.StockExpiringDays, s.ReminderHoursBefore, s.Version);

    private static async Task<NoContent> Save(SettingsModel request, ClinicDb db, CancellationToken ct)
    {
        var s = await db.Settings.SingleAsync(ct);
        db.Expect(s, request.Version);
        (s.OrganisationName, s.BookingDaysBefore, s.BookingDaysAfter, s.EmergencyHours) = (request.OrganisationName.Trim(), request.BookingDaysBefore, request.BookingDaysAfter, request.EmergencyHours);
        (s.FollowUpDaysAhead, s.InvoiceDaysToPay, s.StockExpiringDays, s.ReminderHoursBefore) = (request.FollowUpDaysAhead, request.InvoiceDaysToPay, request.StockExpiringDays, request.ReminderHoursBefore);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
