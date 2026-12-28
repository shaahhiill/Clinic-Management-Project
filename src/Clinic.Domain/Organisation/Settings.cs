using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Referrals;
using Clinic.Domain.Stock;

namespace Clinic.Domain.Organisation;

/// <summary>What the organisation decides for itself. There is one row. The starting values are proposals: see Docs/Rules.md.</summary>
public sealed class Settings : Entity, IAudited, IVersioned
{
    public string OrganisationName { get; set; } = "VitaLoom";

    /// <summary>A booking opens the record to the clinician this long before the visit, and keeps it open this long after.</summary>
    public int BookingDaysBefore { get; set; } = 7;
    public int BookingDaysAfter { get; set; } = 30;
    public int EmergencyHours { get; set; } = (int)EmergencyAccess.Duration.TotalHours;
    public int FollowUpDaysAhead { get; set; } = FollowUp.DaysAhead;
    public int InvoiceDaysToPay { get; set; } = Invoice.DaysToPay;
    public int StockExpiringDays { get; set; } = StockItem.ExpiringDays;
    public int ReminderHoursBefore { get; set; } = 48;
    public uint Version { get; init; }
}
