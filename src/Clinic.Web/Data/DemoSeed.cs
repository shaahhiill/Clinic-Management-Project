using Clinic.Domain.Access;
using Clinic.Domain.Organisation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

/// <summary>Fictional data for development. Never runs outside the Development environment.</summary>
public static class DemoSeed
{
    /// <summary>Published in the README on purpose. These accounts exist only in development databases.</summary>
    public const string Password = "Clinic-Demo-2026";

    public static readonly (string Email, string Name, Role Role)[] Staff =
    [
        ("admin@clinic.example", "Priya Raman", Role.Admin),
        ("doctor@clinic.example", "Dr Tomasz Adler", Role.Doctor),
        ("doctor2@clinic.example", "Dr Helen Osei", Role.Doctor),
        ("nurse@clinic.example", "Marcus Bell", Role.Nurse),
        ("reception@clinic.example", "Joanne Whitlock", Role.Receptionist),
        ("billing@clinic.example", "Sunil Perera", Role.Billing),
    ];

    public static async Task RunAsync(IServiceProvider services)
    {
        if (!services.GetRequiredService<IHostEnvironment>().IsDevelopment())
            throw new InvalidOperationException("Demo data can only be added in the Development environment.");

        var users = services.GetRequiredService<UserManager<User>>();
        foreach (var (email, name, role) in Staff)
        {
            if (await users.FindByEmailAsync(email) is not null) continue;
            var result = await users.CreateAsync(
                new User { UserName = email, Email = email, EmailConfirmed = true, DisplayName = name, Role = role },
                Password);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        var db = services.GetRequiredService<ClinicDb>();
        if (!await db.Sites.AnyAsync()) await AddOrganisationAsync(db);
    }

    /// <summary>Two sites, their rooms, and a rota from last month to two months ahead.</summary>
    private static async Task AddOrganisationAsync(ClinicDb db)
    {
        // Phone numbers are from the ranges Ofcom reserves for fiction.
        var harbour = new Site { Name = "Harbour Street", Address = "14 Harbour Street, Bristol, BS1 0AA", Phone = "0117 496 0110" };
        var millbrook = new Site { Name = "Millbrook", Address = "3 Mill Lane, Bath, BA1 0AA", Phone = "0117 496 0145" };
        Room Add(Site site, string name, RoomType type)
        {
            var room = new Room { SiteId = site.Id, Name = name, Type = type };
            site.Rooms.Add(room);
            return room;
        }
        var room1 = Add(harbour, "Room 1", RoomType.Consulting);
        var room2 = Add(harbour, "Room 2", RoomType.Consulting);
        var treatment = Add(harbour, "Treatment room", RoomType.Treatment);
        var surgery = Add(millbrook, "Surgery", RoomType.Consulting);
        Add(millbrook, "Treatment room", RoomType.Treatment);
        db.AddRange(harbour, millbrook);

        var people = await db.Users.ToDictionaryAsync(u => u.Email!);
        void Describe(string email, string title, string? specialty, string? registration, params Site[] sites)
        {
            var user = people[email];
            (user.JobTitle, user.Specialty, user.RegistrationNumber) = (title, specialty, registration);
            db.AddRange(sites.Select(s => new StaffSite { UserId = user.Id, SiteId = s.Id }));
        }
        Describe("doctor@clinic.example", "GP partner", "General practice", "DEMO-1001", harbour, millbrook);
        Describe("doctor2@clinic.example", "Salaried GP", "Dermatology", "DEMO-1002", harbour);
        Describe("nurse@clinic.example", "Practice nurse", null, "DEMO-2001", harbour);
        Describe("reception@clinic.example", "Reception lead", null, null, harbour, millbrook);
        Describe("billing@clinic.example", "Finance officer", null, null, harbour, millbrook);
        Describe("admin@clinic.example", "Practice manager", null, null);

        void Shift(string email, Site site, Room room, DateOnly date, int start, int end) => db.Add(new RotaShift
        {
            UserId = people[email].Id, SiteId = site.Id, RoomId = room.Id, Date = date, Start = new(start, 0), End = new(end, 0),
        });
        var today = DateOnly.FromDateTime(DateTime.Today);
        for (var day = today.AddDays(-30); day <= today.AddDays(60); day = day.AddDays(1))
        {
            // Weekdays, plus every day in the first week so that a demo always has a clinic running.
            var isOpen = day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) || (day >= today && day < today.AddDays(7));
            if (!isOpen) continue;
            if (day.DayOfWeek is DayOfWeek.Thursday) Shift("doctor@clinic.example", millbrook, surgery, day, 9, 17);
            else Shift("doctor@clinic.example", harbour, room1, day, 9, 17);
            if (day.DayOfWeek is not DayOfWeek.Friday) Shift("doctor2@clinic.example", harbour, room2, day, 10, 18);
            Shift("nurse@clinic.example", harbour, treatment, day, 8, 16);
        }
        db.Add(new StaffAbsence
        {
            UserId = people["doctor2@clinic.example"].Id, From = today.AddDays(10), To = today.AddDays(14), Type = AbsenceType.AnnualLeave,
        });
        await db.SaveChangesAsync();
    }
}
