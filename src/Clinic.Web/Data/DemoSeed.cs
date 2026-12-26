using Clinic.Domain.Access;
using Microsoft.AspNetCore.Identity;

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
    }
}
