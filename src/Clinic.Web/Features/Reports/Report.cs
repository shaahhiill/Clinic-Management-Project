using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Labs;
using Clinic.Domain.Visits;
using Clinic.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Reports;

/// <param name="ClinicianId">Set when the reader may see only their own work.</param>
public sealed record ReportScope(ClinicDb Db, Guid SiteId, DateOnly From, DateOnly To, DateOnly Today, Guid? ClinicianId, int ExpiringDays)
{
    public DateTimeOffset Start => ClinicTime.StartOf(From);
    public DateTimeOffset End => ClinicTime.StartOf(To.AddDays(1));
}

/// <param name="Slug">Part of the address, so it must not change.</param>
/// <param name="HasPeriod">False when it shows how things are now.</param>
/// <param name="CanSend">False when each reader would see something different.</param>
public sealed record Report(
    string Slug, string Title, string Description, Permission Permission, bool HasPeriod, bool CanSend, Func<ReportScope, CancellationToken, Task<ReportTable>> Build)
{
    /// <summary>Patients appear by clinic ID only. A file leaves the system's protection, so it carries as little as possible.</summary>
    public static readonly IReadOnlyList<Report> All =
    [
        new("appointments", "Appointments", "Every appointment in the period, and what became of it.", Permission.ReportsAppointments, true, true, AppointmentsAsync),
        new("schedules", "Schedules", "Who works when, and how much of each shift is booked. Absences are left out.", Permission.ReportsAppointments, true, true, SchedulesAsync),
        new("attendance", "Attendance", "How many patients came, did not attend or cancelled, and how long they waited.", Permission.ReportsAppointments, true, true, AttendanceAsync),
        new("activity", "Clinical activity", "Finished consultations, prescriptions, lab orders and referrals for each clinician.", Permission.ReportsClinical, true, false, ActivityAsync),
        new("income", "Income", "Payments and refunds for each day, by method.", Permission.ReportsFinancial, true, true, IncomeAsync),
        new("outstanding", "Money owed", "Issued invoices that are not fully paid, oldest debt first, as they are now.", Permission.ReportsFinancial, false, true, OutstandingAsync),
        new("stock", "Stock", "What the site has now, and what is low, expired or expiring soon.", Permission.ReportsOperational, false, true, StockAsync),
    ];

    private static readonly Dictionary<AppointmentStatus, string> StatusWords = new()
    {
        [AppointmentStatus.Scheduled] = "Booked", [AppointmentStatus.Arrived] = "Arrived", [AppointmentStatus.InConsultation] = "In consultation",
        [AppointmentStatus.Completed] = "Completed", [AppointmentStatus.Cancelled] = "Cancelled", [AppointmentStatus.DidNotAttend] = "Did not attend",
    };

    private static readonly Dictionary<AppointmentType, string> TypeWords = new()
    {
        [AppointmentType.Consultation] = "Consultation", [AppointmentType.FollowUp] = "Follow-up", [AppointmentType.Procedure] = "Procedure", [AppointmentType.HealthCheck] = "Health check",
    };

    private static IQueryable<Appointment> Visits(ReportScope s) => s.Db.Appointments.AsNoTracking().Where(a => a.SiteId == s.SiteId && a.Start >= s.Start && a.Start < s.End);

    private static async Task<ReportTable> AppointmentsAsync(ReportScope s, CancellationToken ct)
    {
        var found = await (from a in Visits(s)
                           join p in s.Db.Patients on a.PatientId equals p.Id
                           join u in s.Db.Users on a.ClinicianId equals u.Id
                           orderby a.Start, u.DisplayName
                           select new { a.Start, a.End, p.ClinicNumber, u.DisplayName, a.Type, a.Status }).ToListAsync(ct);
        return new(["Date", "Time", "Minutes", "Clinic ID", "Clinician", "Type", "Status"],
            [.. found.Select(x => new object?[]
            {
                ClinicTime.Date(x.Start), TimeOnly.FromDateTime(ClinicTime.Local(x.Start)), (int)(x.End - x.Start).TotalMinutes, $"C-{x.ClinicNumber:D6}", x.DisplayName, TypeWords[x.Type], StatusWords[x.Status],
            })]);
    }

    private static async Task<ReportTable> SchedulesAsync(ReportScope s, CancellationToken ct)
    {
        var shifts = await (from x in s.Db.Shifts
                            join u in s.Db.Users on x.UserId equals u.Id
                            where x.SiteId == s.SiteId && x.Date >= s.From && x.Date <= s.To && !s.Db.Absences.Any(a => a.UserId == x.UserId && a.From <= x.Date && x.Date <= a.To)
                            orderby x.Date, x.Start, u.DisplayName
                            select new { Shift = x, u.DisplayName, Room = s.Db.Rooms.Where(r => r.Id == x.RoomId).Select(r => r.Name).FirstOrDefault() }).AsNoTracking().ToListAsync(ct);
        var visits = (await Visits(s).Where(a => a.Status != AppointmentStatus.Cancelled).Select(a => new { a.ClinicianId, a.Start, a.End }).ToListAsync(ct))
            .Select(v => (v.ClinicianId, Start: ClinicTime.Local(v.Start), Minutes: (int)(v.End - v.Start).TotalMinutes)).ToLookup(v => (v.ClinicianId, DateOnly.FromDateTime(v.Start)));
        return new(["Date", "Clinician", "Room", "From", "To", "Appointments", "Booked"],
            [.. shifts.Select(x =>
            {
                var booked = visits[(x.Shift.UserId, x.Shift.Date)].Where(v => TimeOnly.FromDateTime(v.Start) >= x.Shift.Start && TimeOnly.FromDateTime(v.Start) < x.Shift.End).ToList();
                return new object?[]
                {
                    x.Shift.Date, x.DisplayName, x.Room, x.Shift.Start, x.Shift.End, booked.Count, Percent(booked.Sum(v => v.Minutes), (int)(x.Shift.End - x.Shift.Start).TotalMinutes),
                };
            })]);
    }

    private static async Task<ReportTable> AttendanceAsync(ReportScope s, CancellationToken ct)
    {
        var visits = await (from a in Visits(s)
                            join u in s.Db.Users on a.ClinicianId equals u.Id
                            select new
                            {
                                u.Id, u.DisplayName, a.Status, a.ArrivedAt,
                                StartedAt = s.Db.Consultations.Where(c => c.AppointmentId == a.Id).Select(c => (DateTimeOffset?)c.StartedAt).FirstOrDefault(),
                            }).ToListAsync(ct);
        object?[] Row(string name, IReadOnlyCollection<(AppointmentStatus Status, TimeSpan? Wait)> all)
        {
            int Count(params AppointmentStatus[] statuses) => all.Count(v => statuses.Contains(v.Status));
            var (came, missed) = (Count(AppointmentStatus.Arrived, AppointmentStatus.InConsultation, AppointmentStatus.Completed), Count(AppointmentStatus.DidNotAttend));
            var waits = all.Select(v => v.Wait).OfType<TimeSpan>().ToList();
            return
            [
                name, all.Count, came, missed, Count(AppointmentStatus.Cancelled), Count(AppointmentStatus.Scheduled), Percent(missed, came + missed),
                waits.Count == 0 ? null : (int)Math.Round(waits.Average(w => w.TotalMinutes)),
            ];
        }
        // Someone taken in early did not wait.
        var known = visits.Select(v => (v.Id, v.DisplayName, Visit: (v.Status, Wait: v.StartedAt is { } began && v.ArrivedAt is { } came ? (began > came ? began - came : TimeSpan.Zero) : (TimeSpan?)null))).ToList();
        return new(["Clinician", "Booked", "Came", "Did not attend", "Cancelled", "Still to come", "Missed", "Average wait, minutes"],
            [.. known.GroupBy(v => (v.Id, v.DisplayName)).OrderBy(g => g.Key.DisplayName).Select(g => Row(g.Key.DisplayName, [.. g.Select(v => v.Visit)]))],
            known.Count == 0 ? null : Row("Everyone", [.. known.Select(v => v.Visit)]));
    }

    private static async Task<ReportTable> ActivityAsync(ReportScope s, CancellationToken ct)
    {
        var (db, site, start, end, only) = (s.Db, s.SiteId, s.Start, s.End, s.ClinicianId);
        var visits = await (from c in db.Consultations
                            join a in db.Appointments on c.AppointmentId equals a.Id
                            where a.SiteId == site && c.CompletedAt >= start && c.CompletedAt < end && (only == null || c.ClinicianId == only)
                            group c by c.ClinicianId into g
                            select new { g.Key, Count = g.Count(), Patients = g.Select(c => c.PatientId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, ct);
        var prescriptions = await (from p in db.Prescriptions
                                   join c in db.Consultations on p.ConsultationId equals c.Id
                                   join a in db.Appointments on c.AppointmentId equals a.Id
                                   where a.SiteId == site && p.CancelledAt == null && p.IssuedAt >= start && p.IssuedAt < end && (only == null || p.PrescriberId == only)
                                   group p by p.PrescriberId into g
                                   select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var labs = await (from o in db.LabOrders
                          from step in o.Steps
                          where step.Number == 1 && o.SiteId == site && o.Status != LabStatus.Cancelled && o.OrderedAt >= start && o.OrderedAt < end && (only == null || step.By == only)
                          group o by step.By into g
                          select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var referrals = await db.Referrals.Where(r => r.SiteId == site && r.Status != Domain.Referrals.ReferralStatus.Cancelled && r.WrittenAt >= start && r.WrittenAt < end && (only == null || r.AuthorId == only))
            .GroupBy(r => r.AuthorId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var people = visits.Keys.Union(prescriptions.Keys).Union(labs.Keys).Union(referrals.Keys).ToList();
        var names = await db.Users.Where(u => people.Contains(u.Id)).OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName }).ToListAsync(ct);
        return new(["Clinician", "Consultations", "Patients seen", "Prescriptions in visits", "Lab orders", "Referrals"],
            [.. names.Select(n => new object?[]
            {
                n.DisplayName, visits.GetValueOrDefault(n.Id)?.Count ?? 0, visits.GetValueOrDefault(n.Id)?.Patients ?? 0, prescriptions.GetValueOrDefault(n.Id), labs.GetValueOrDefault(n.Id), referrals.GetValueOrDefault(n.Id),
            })]);
    }

    private static async Task<ReportTable> IncomeAsync(ReportScope s, CancellationToken ct)
    {
        var payments = await (from p in s.Db.Set<Payment>()
                              join i in s.Db.Invoices on p.InvoiceId equals i.Id
                              where i.SiteId == s.SiteId && p.Date >= s.From && p.Date <= s.To
                              select new { p.Date, p.Method, p.IsRefund, p.Amount }).ToListAsync(ct);
        object?[] Row(object? first, IReadOnlyCollection<(PaymentMethod Method, bool IsRefund, decimal Amount)> all)
        {
            decimal Paid(PaymentMethod method) => all.Where(p => !p.IsRefund && p.Method == method).Sum(p => p.Amount);
            var refunds = all.Where(p => p.IsRefund).Sum(p => p.Amount);
            return [first, Paid(PaymentMethod.Cash), Paid(PaymentMethod.Card), Paid(PaymentMethod.BankTransfer), Paid(PaymentMethod.Cheque), refunds, all.Where(p => !p.IsRefund).Sum(p => p.Amount) - refunds];
        }
        var known = payments.Select(p => (p.Date, Payment: (p.Method, p.IsRefund, p.Amount))).ToList();
        return new(["Date", "Cash", "Card", "Bank transfer", "Cheque", "Refunded", "Income"],
            [.. known.GroupBy(p => p.Date).OrderBy(g => g.Key).Select(g => Row(g.Key, [.. g.Select(p => p.Payment)]))],
            known.Count == 0 ? null : Row("Total", [.. known.Select(p => p.Payment)]));
    }

    private static async Task<ReportTable> OutstandingAsync(ReportScope s, CancellationToken ct)
    {
        var owed = await (from i in s.Db.Invoices
                          join p in s.Db.Patients on i.PatientId equals p.Id
                          where i.SiteId == s.SiteId && i.IssuedAt != null && i.Total - i.Credited - i.Paid > 0
                          orderby i.DueDate, i.Number
                          select new { Invoice = i, p.ClinicNumber }).AsNoTracking().ToListAsync(ct);
        return new(["Invoice", "Clinic ID", "Issued", "Due", "Days overdue", "Charged", "Paid", "Owed"],
            [.. owed.Select(x => new object?[]
            {
                x.Invoice.Reference, $"C-{x.ClinicNumber:D6}", ClinicTime.Date(x.Invoice.IssuedAt!.Value), x.Invoice.DueDate, Math.Max(0, s.Today.DayNumber - x.Invoice.DueDate!.Value.DayNumber),
                x.Invoice.Total - x.Invoice.Credited, x.Invoice.Paid, x.Invoice.Balance,
            })],
            owed.Count == 0 ? null : ["Total", null, null, null, null, owed.Sum(x => x.Invoice.Total - x.Invoice.Credited), owed.Sum(x => x.Invoice.Paid), owed.Sum(x => x.Invoice.Balance)]);
    }

    private static async Task<ReportTable> StockAsync(ReportScope s, CancellationToken ct)
    {
        var items = await s.Db.StockItems.AsNoTracking().Include(i => i.Batches.Where(b => b.Quantity > 0)).Where(i => i.SiteId == s.SiteId)
            .Join(s.Db.Medications, i => i.MedicationId, m => m.Id, (i, m) => new { Item = i, Medicine = m }).ToListAsync(ct);
        return new(["Medicine", "Counted in", "Can be used", "Order at", "Low", "Expiring soon", "Expired", "Next expiry"],
            [.. items.OrderBy(x => x.Medicine.FullName, StringComparer.OrdinalIgnoreCase).Select(x => new object?[]
            {
                x.Medicine.FullName, x.Item.Unit, x.Item.Usable(s.Today), x.Item.ReorderAt, x.Item.IsLow(s.Today) ? "Low" : "No",
                x.Item.Batches.Where(b => b.IsExpiringSoon(s.Today, s.ExpiringDays)).Sum(b => b.Quantity), x.Item.Batches.Where(b => b.IsExpired(s.Today)).Sum(b => b.Quantity),
                x.Item.Batches.Where(b => !b.IsExpired(s.Today)).Select(b => (DateOnly?)b.ExpiresOn).Min(),
            })]);
    }

    private static string? Percent(int part, int whole) => whole == 0 ? null : $"{Math.Round(100m * part / whole, MidpointRounding.AwayFromZero)}%";
}
