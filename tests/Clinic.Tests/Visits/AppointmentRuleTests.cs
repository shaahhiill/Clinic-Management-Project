using Clinic.Domain;
using Clinic.Domain.Visits;

namespace Clinic.Tests.Visits;

public sealed class AppointmentRuleTests
{
    private static readonly DateTimeOffset Nine = new(2027, 1, 12, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Someone = Guid.NewGuid();

    private static Appointment Booked() => new()
    {
        PatientId = Guid.NewGuid(), ClinicianId = Guid.NewGuid(), SiteId = Guid.NewGuid(), Start = Nine, End = Nine.AddMinutes(30), Type = AppointmentType.Consultation,
    };

    /// <summary>The status rules in Docs/Rules.md. Every pair not listed there must be refused.</summary>
    [Fact]
    public void Only_the_listed_status_changes_are_allowed()
    {
        (AppointmentStatus[] Path, AppointmentStatus[] Next)[] rules =
        [
            ([], [AppointmentStatus.Arrived, AppointmentStatus.Cancelled, AppointmentStatus.DidNotAttend]),
            ([AppointmentStatus.Arrived], [AppointmentStatus.InConsultation, AppointmentStatus.Cancelled]),
            ([AppointmentStatus.Arrived, AppointmentStatus.InConsultation], [AppointmentStatus.Completed]),
            ([AppointmentStatus.Arrived, AppointmentStatus.InConsultation, AppointmentStatus.Completed], []),
            ([AppointmentStatus.Cancelled], []),
            ([AppointmentStatus.DidNotAttend], []),
        ];
        foreach (var (path, allowed) in rules)
        {
            var ok = Enum.GetValues<AppointmentStatus>().Where(next =>
            {
                var appointment = Booked();
                foreach (var step in path) Assert.Null(appointment.MoveTo(step, Someone, Nine.AddMinutes(5), "Reason"));
                return appointment.MoveTo(next, Someone, Nine.AddMinutes(5), "Reason") is null;
            });
            Assert.Equal(allowed.Order(), ok.Order());
        }
    }

    [Fact]
    public void Status_changes_need_the_right_day_time_and_reason()
    {
        Assert.NotNull(Booked().MoveTo(AppointmentStatus.Arrived, Someone, Nine.AddDays(-1)));
        Assert.NotNull(Booked().MoveTo(AppointmentStatus.DidNotAttend, Someone, Nine.AddMinutes(-1)));
        Assert.NotNull(Booked().MoveTo(AppointmentStatus.Cancelled, Someone, Nine, " "));
        var appointment = Booked();
        appointment.MoveTo(AppointmentStatus.Cancelled, Someone, Nine, "Feeling better");
        Assert.Equal("Feeling better", Assert.Single(appointment.Changes).Reason);
    }

    [Fact]
    public void Free_times_leave_out_anything_that_touches_a_booking()
    {
        var times = FreeTimes.Find(Nine, Nine.AddHours(2), TimeSpan.FromMinutes(30), [(Nine.AddMinutes(30), Nine.AddMinutes(50))]);
        Assert.Equal([0, 60, 75, 90], times.Select(t => (int)(t - Nine).TotalMinutes));
    }

    [Fact]
    public void Clinic_time_follows_the_clocks()
    {
        Assert.Equal(new DateTimeOffset(2027, 7, 1, 8, 0, 0, TimeSpan.Zero), ClinicTime.Moment(new(2027, 7, 1), new(9, 0)));
        Assert.Equal(new DateTimeOffset(2027, 1, 12, 9, 0, 0, TimeSpan.Zero), ClinicTime.Moment(new(2027, 1, 12), new(9, 0)));
        Assert.Null(ClinicTime.Moment(new(2027, 3, 28), new(1, 30))); // The hour skipped in spring.
    }
}
