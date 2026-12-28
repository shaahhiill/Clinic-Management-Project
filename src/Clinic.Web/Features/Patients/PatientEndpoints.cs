using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Clinic.Domain.Access;
using Clinic.Domain.Patients;
using Clinic.Web.Data;
using Clinic.Web.Features.Account;
using Clinic.Web.Features.Portal;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Features.Patients;

public sealed record PatientSearch([property: MaxLength(100)] string Text, [property: Range(1, 10_000)] int Page);

/// <summary>Enough to identify someone, and nothing else. Shown even for records the user cannot open.</summary>
public sealed record PatientMatch(Guid Id, string FirstName, string LastName, DateOnly DateOfBirth, string ClinicId, bool IsActive, bool CanOpen);

public sealed record PatientMatches(IReadOnlyList<PatientMatch> Items, int Total, int PageSize);

public sealed record AllergyResponse(Guid Id, string Substance, string Reaction, Severity Severity);

/// <summary>What every patient screen shows at the top.</summary>
public sealed record PatientBanner(
    Guid Id, string FirstName, string LastName, DateOnly DateOfBirth, int Age, Sex Sex, string ClinicId, string? NhsNumber,
    bool IsActive, AllergyStatus AllergyStatus, IReadOnlyList<AllergyResponse> Allergies, DateTimeOffset? EmergencyAccessUntil);

public sealed record PatientDetails(
    string? NhsNumber, string FirstName, string LastName, DateOnly DateOfBirth, Sex Sex, string? Phone, string? Email,
    string? Address, string? NextOfKinName, string? NextOfKinPhone, bool AllowsEmail, bool IsActive, uint Version);

public sealed record PatientRequest(
    [property: MaxLength(20)] string? NhsNumber,
    [property: Required(ErrorMessage = "Enter a first name."), MaxLength(100)] string FirstName,
    [property: Required(ErrorMessage = "Enter a last name."), MaxLength(100)] string LastName,
    DateOnly DateOfBirth, Sex Sex,
    [property: MaxLength(30)] string? Phone,
    [property: MaxLength(254)] string? Email,
    [property: MaxLength(300)] string? Address,
    [property: MaxLength(200)] string? NextOfKinName,
    [property: MaxLength(30)] string? NextOfKinPhone,
    bool AllowsEmail, bool IsActive, uint Version) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NhsNumber.Clean() is { } nhs && Domain.Patients.NhsNumber.Parse(nhs) is null)
            yield return new("This is not a valid NHS number. Check each digit.", [nameof(NhsNumber)]);
        if (DateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)) || DateOfBirth.Year < 1900)
            yield return new("Check the date of birth.", [nameof(DateOfBirth)]);
        if (Phone.Clean() is null && Email.Clean() is null && Address.Clean() is null)
            yield return new("Enter a phone number, email or address.", [nameof(Phone)]);
        if (Email.Clean() is { } email && !new EmailAddressAttribute().IsValid(email))
            yield return new("Enter a full email address.", [nameof(Email)]);
        if (AllowsEmail && Email.Clean() is null) yield return new("Enter the address to use, or turn off email messages.", [nameof(Email)]);
    }
}

/// <param name="AssignedDoctorId">Who looks after this patient. Without one, no doctor can open the record routinely.</param>
/// <param name="IsNotDuplicate">True once the person registering has looked at the likely duplicates.</param>
public sealed record RegisterRequest(PatientRequest Patient, Guid? AssignedDoctorId, bool IsNotDuplicate);

/// <param name="Id">Null when nothing was saved because likely duplicates must be checked first.</param>
public sealed record RegisterResponse(Guid? Id, IReadOnlyList<PatientMatch> Duplicates);

/// <param name="HasClosedAccount">The new email address closed the patient's online account. They need a new invitation, in person.</param>
public sealed record PatientEdited(bool HasClosedAccount);

public static class PatientEndpoints
{
    private const int PageSize = 25;

    public static void MapPatients(this IEndpointRouteBuilder app)
    {
        var patients = app.MapGroup("/api/patients").WithTags("Patients");
        // A POST, so that names and dates of birth never appear in an address or an access log.
        patients.MapPost("/search", Search).Requires(Permission.DemographicsRead).AllowsDemo();
        patients.MapPost("", Register).Requires(Permission.DemographicsWrite);
        patients.MapGet("/{patientId:guid}", GetBanner).Requires(Permission.DemographicsRead);
        patients.MapGet("/{patientId:guid}/details", GetDetails).Requires(Permission.DemographicsRead);
        patients.MapPut("/{patientId:guid}/details", Edit).Requires(Permission.DemographicsWrite);
    }

    private static async Task<Ok<PatientMatches>> Search(
        PatientSearch request, ClinicDb db, Records records, CancellationToken ct)
    {
        var text = request.Text.Trim();
        var visible = records.Visible();
        var found = text.Length == 0 ? visible.Where(p => p.IsActive) : Matching(db.Patients, text);
        var total = await found.CountAsync(ct);
        var items = await found.OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ThenBy(p => p.ClinicNumber)
            .Skip((request.Page - 1) * PageSize).Take(PageSize)
            .Select(p => new PatientMatch(p.Id, p.FirstName, p.LastName, p.DateOfBirth, p.ClinicId, p.IsActive, visible.Any(v => v.Id == p.Id)))
            .ToListAsync(ct);
        db.Audit(AuditActions.Searched, nameof(Patient));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new PatientMatches(items, total, PageSize));
    }

    /// <summary>Understands a clinic ID, an NHS number, a date of birth, a phone number or parts of a name.</summary>
    private static IQueryable<Patient> Matching(IQueryable<Patient> patients, string text)
    {
        if (text.StartsWith("C-", StringComparison.OrdinalIgnoreCase) && int.TryParse(text[2..], out var number))
            return patients.Where(p => p.ClinicNumber == number);
        if (NhsNumber.Parse(text) is { } nhs) return patients.Where(p => p.NhsNumber == nhs);
        string[] formats = ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "yyyy-M-d", "d MMM yyyy", "d MMMM yyyy"];
        if (DateOnly.TryParseExact(text, formats, CultureInfo.GetCultureInfo("en-GB"), DateTimeStyles.None, out var birth))
            return patients.Where(p => p.DateOfBirth == birth);

        var digits = string.Concat(text.Where(char.IsAsciiDigit));
        if (digits.Length >= 6 && !text.Any(char.IsLetter))
            return patients.Where(p => p.Phone != null && p.Phone.Replace(" ", "").EndsWith(digits));

        foreach (var word in text.Split((char[])[' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            var part = "%" + word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            patients = patients.Where(p => EF.Functions.ILike(p.FirstName, part) || EF.Functions.ILike(p.LastName, part));
        }
        return patients;
    }

    private static async Task<Results<Ok<RegisterResponse>, ValidationProblem>> Register(
        RegisterRequest request, ClinicDb db, Records records, CancellationToken ct)
    {
        var input = request.Patient;
        if (request.AssignedDoctorId is { } doctor && !await db.IsDoctorAsync(doctor, ct))
            return Input.Invalid("assignedDoctorId", "Choose a doctor from the list.");

        var visible = records.Visible();
        var (first, last, nhs) = (input.FirstName.Trim(), input.LastName.Trim(), Nhs(input));
        var name = $"{first} {last}";
        var phone = input.Phone.Clean()?.Replace(" ", "", StringComparison.Ordinal);
        var likely = await db.Patients
            .Where(p => (nhs != null && p.NhsNumber == nhs)
                || (EF.Functions.TrigramsSimilarity(p.FirstName + " " + p.LastName, name) > 0.4
                    && (p.DateOfBirth == input.DateOfBirth || (phone != null && p.Phone!.Replace(" ", "") == phone))))
            .OrderBy(p => p.LastName).Take(10)
            .Select(p => new PatientMatch(p.Id, p.FirstName, p.LastName, p.DateOfBirth, p.ClinicId, p.IsActive, visible.Any(v => v.Id == p.Id)))
            .ToListAsync(ct);
        // It finds people by name and date of birth, so it is a search like any other.
        db.Audit(AuditActions.Searched, nameof(Patient));
        if (likely.Count > 0 && !request.IsNotDuplicate)
        {
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(new RegisterResponse(null, likely));
        }

        var patient = new Patient
        {
            FirstName = first, LastName = last, DateOfBirth = input.DateOfBirth, Sex = input.Sex, RegisteredAt = records.Now,
        };
        Apply(input, patient);
        db.Add(patient);
        if (likely.Count > 0) db.Audit(AuditActions.DuplicateDismissed, nameof(Patient), patient.Id, patient.Id);
        if (request.AssignedDoctorId is { } doctorId)
            db.Add(new CareAssignment { PatientId = patient.Id, DoctorId = doctorId, Role = CareRole.Assigned, From = records.Today });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new RegisterResponse(patient.Id, []));
    }

    private static async Task<Results<Ok<PatientBanner>, NotFound>> GetBanner(
        Guid patientId, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.OpenAsync(patientId, "Record", ct) is not { } p) return TypedResults.NotFound();
        var now = records.Now;
        var emergency = await db.EmergencyAccess.Where(e => e.PatientId == patientId && e.UserId == current.UserId && e.ExpiresAt > now)
            .MaxAsync(e => (DateTimeOffset?)e.ExpiresAt, ct);
        var today = records.Today;
        var age = today.Year - p.DateOfBirth.Year - (p.DateOfBirth.AddYears(today.Year - p.DateOfBirth.Year) > today ? 1 : 0);
        return TypedResults.Ok(new PatientBanner(p.Id, p.FirstName, p.LastName, p.DateOfBirth, age, p.Sex, p.ClinicId, p.NhsNumber,
            p.IsActive, p.AllergyStatus,
            [.. p.Allergies.OrderByDescending(a => a.Severity).ThenBy(a => a.Substance).Select(a => new AllergyResponse(a.Id, a.Substance, a.Reaction, a.Severity))],
            emergency));
    }

    private static async Task<Results<Ok<PatientDetails>, NotFound>> GetDetails(Guid patientId, Records records, CancellationToken ct) =>
        await records.OpenAsync(patientId, "Details", ct) is { } p
            ? TypedResults.Ok(new PatientDetails(p.NhsNumber, p.FirstName, p.LastName, p.DateOfBirth, p.Sex, p.Phone, p.Email, p.Address,
                p.NextOfKinName, p.NextOfKinPhone, p.AllowsEmail, p.IsActive, p.Version))
            : TypedResults.NotFound();

    private static async Task<Results<Ok<PatientEdited>, NotFound>> Edit(
        Guid patientId, PatientRequest request, ClinicDb db, Records records, CurrentUser current, CancellationToken ct)
    {
        if (await records.ForChangeAsync(patientId, ct) is not { } patient) return TypedResults.NotFound();
        db.Expect(patient, request.Version);
        (patient.FirstName, patient.LastName) = (request.FirstName.Trim(), request.LastName.Trim());
        (patient.DateOfBirth, patient.Sex) = (request.DateOfBirth, request.Sex);
        var before = patient.Email;
        Apply(request, patient);
        var hasNewAddress = !string.Equals(before, patient.Email, StringComparison.OrdinalIgnoreCase);
        if (hasNewAddress) patient.EmailSetBy = current.UserId;
        var hasClosed = hasNewAddress && await PatientAccountEndpoints.CloseIfAddressChangedAsync(patient, db, current.RequiredUserId, records.Now, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new PatientEdited(hasClosed));
    }

    private static string? Nhs(PatientRequest request) => request.NhsNumber.Clean() is { } text ? NhsNumber.Parse(text) : null;

    private static void Apply(PatientRequest request, Patient patient)
    {
        patient.NhsNumber = Nhs(request);
        patient.Phone = request.Phone.Clean();
        patient.Email = request.Email.Clean();
        patient.Address = request.Address.Clean();
        patient.NextOfKinName = request.NextOfKinName.Clean();
        patient.NextOfKinPhone = request.NextOfKinPhone.Clean();
        patient.AllowsEmail = request.AllowsEmail;
        patient.IsActive = request.IsActive;
    }

    public static Task<bool> IsDoctorAsync(this ClinicDb db, Guid userId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Id == userId && u.Role == Role.Doctor && u.IsActive, ct);
}
