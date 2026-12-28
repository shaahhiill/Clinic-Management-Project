using Clinic.Domain;
using Clinic.Domain.Access;
using Clinic.Domain.Billing;
using Clinic.Domain.Labs;
using Clinic.Domain.Medicines;
using Clinic.Domain.Messages;
using Clinic.Domain.Organisation;
using Clinic.Domain.Patients;
using Clinic.Domain.Referrals;
using Clinic.Domain.Stock;
using Clinic.Domain.Visits;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Web.Data;

/// <summary>Fictional data for development, the tests and a hosted demo.</summary>
public static class DemoSeed
{
    /// <summary>Published in the README on purpose, for development databases. A hosted demo gets a private one through Demo:Password.</summary>
    public const string Password = "Clinic-Demo-2026";

    public const string PatientEmail = "patient@clinic.example";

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
        if (!services.GetRequiredService<IHostEnvironment>().IsDevelopment() && !services.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing"))
            throw new InvalidOperationException("Demo accounts can only be added in the Development environment.");

        var users = services.GetRequiredService<UserManager<User>>();
        var password = services.GetRequiredService<IConfiguration>()["Demo:Password"] ?? Password;
        foreach (var (email, name, role) in Staff)
        {
            if (await users.FindByEmailAsync(email) is not null) continue;
            var result = await users.CreateAsync(
                new User { UserName = email, Email = email, EmailConfirmed = true, DisplayName = name, Role = role, HasChosenPassword = true },
                password);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        var db = services.GetRequiredService<ClinicDb>();
        if (!await db.Sites.AnyAsync()) await AddOrganisationAsync(db);
        await AddRotaAsync(db);
        if (!await db.Patients.AnyAsync()) await AddPatientsAsync(db);
        await AddAppointmentsAsync(db);
        if (!await db.Consultations.AnyAsync()) await AddConsultationsAsync(db);
        if (!await db.Medications.AnyAsync()) await AddMedicinesAsync(db);
        if (!await db.Services.AnyAsync()) await AddBillingAsync(db);
        if (!await db.LabTests.AnyAsync()) await AddLabsAsync(db);
        if (!await db.FollowUps.AnyAsync()) await AddFollowUpsAsync(db);
        if (!await db.StockItems.AnyAsync()) await AddStockAsync(db);
        if (!await db.PatientAccounts.AnyAsync()) await AddPatientAccountAsync(db, users, password);
    }

    /// <summary>For a demo that stays up: gives the coming days a rota and bookings, and lets time pass for the bookings that are over.
    /// Does nothing where the sample clinic is not installed.</summary>
    public static async Task KeepCurrentAsync(ClinicDb db)
    {
        if (await db.Users.CountAsync(u => Staff.Select(s => s.Email).Contains(u.Email)) != Staff.Length || !await db.Patients.AnyAsync()) return;
        await AddRotaAsync(db);
        await AddAppointmentsAsync(db);
        var now = DateTimeOffset.UtcNow;
        var over = now.AddMinutes(-20);
        var reception = await db.Users.Where(u => u.Role == Role.Receptionist).Select(u => u.Id).FirstAsync();
        foreach (var visit in await db.Appointments.Where(a => (a.Status == AppointmentStatus.Scheduled || a.Status == AppointmentStatus.Arrived) && a.End < over).ToListAsync())
            Advance(visit, now, reception);
        await db.SaveChangesAsync();
    }

    /// <summary>Brings a visit to where it would be by now.</summary>
    private static void Advance(Appointment visit, DateTimeOffset now, Guid reception)
    {
        if (visit.Status is AppointmentStatus.Scheduled && visit.Start < now.AddMinutes(10)) visit.MoveTo(AppointmentStatus.Arrived, reception, visit.Start.AddMinutes(-10));
        if (visit.Status is not AppointmentStatus.Arrived || visit.End >= now.AddMinutes(-20)) return;
        visit.MoveTo(AppointmentStatus.InConsultation, visit.ClinicianId, visit.Start);
        visit.MoveTo(AppointmentStatus.Completed, visit.ClinicianId, visit.End);
    }

    /// <summary>One patient's login, for someone with something on every page.</summary>
    private static async Task AddPatientAccountAsync(ClinicDb db, UserManager<User> users, string password)
    {
        var patient = await db.Patients.OrderByDescending(p => db.LabOrders.Any(o => o.PatientId == p.Id && o.Status == LabStatus.Released))
            .ThenByDescending(p => db.Prescriptions.Any(x => x.PatientId == p.Id) && db.Prescriptions.Count(x => x.PatientId == p.Id) < 20)
            .ThenByDescending(p => p.AllergyStatus == AllergyStatus.Recorded).ThenBy(p => p.ClinicNumber).FirstAsync();
        var user = new User { UserName = PatientEmail, Email = PatientEmail, EmailConfirmed = true, DisplayName = $"{patient.FirstName} {patient.LastName}", Role = Role.Patient, HasChosenPassword = true };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
        db.Add(new PatientAccount
        {
            PatientId = patient.Id, UserId = user.Id, IdentityCheck = IdentityCheck.Passport, InvitedAt = DateTimeOffset.UtcNow,
            InvitedBy = await db.Users.Where(u => u.Role == Role.Receptionist).Select(u => u.Id).FirstAsync(),
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Some of each kind: plenty, low, none, expiring soon and expired.</summary>
    private static async Task AddStockAsync(ClinicDb db)
    {
        var now = DateTimeOffset.UtcNow;
        var today = ClinicTime.Date(now);
        var nurse = await db.Users.Where(u => u.Role == Role.Nurse).Select(u => u.Id).FirstAsync();
        var medicines = await db.Medications.Where(m => m.IsSample).OrderBy(m => m.Name).ThenBy(m => m.Strength).ToListAsync();
        foreach (var site in await db.Sites.OrderBy(s => s.Name).Select(s => s.Id).ToListAsync())
            foreach (var (medicine, i) in medicines.Select((m, i) => (m, i)))
            {
                var item = new StockItem { SiteId = site, MedicationId = medicine.Id, Unit = medicine.Form == "inhaler" ? "inhalers" : medicine.Form, ReorderAt = 100 };
                void Deliver(int expiresIn, int quantity, int daysAgo) =>
                    item.Receive(Guid.NewGuid(), $"DEMO-{i + 1}{expiresIn:D3}", today.AddDays(expiresIn), quantity, "Demo delivery", nurse, now.AddDays(-daysAgo));
                if (i % 4 != 1) Deliver(400 + i, 280, 60);
                if (i % 4 == 1) Deliver(300, 60, 40);
                if (i % 4 == 2) Deliver(30, 84, 90);
                if (i % 4 == 3) Deliver(-5, 56, 200);
                if (i % 4 == 0) item.Batches[0].Move(Guid.NewGuid(), MovementType.Issued, 28, "Demo. Used in clinic", nurse, now.AddDays(-2));
                db.Add(item);
            }
        await db.SaveChangesAsync();
    }

    /// <summary>Some overdue, some due and some later, referrals at every step, and a failed message.</summary>
    private static async Task AddFollowUpsAsync(ClinicDb db)
    {
        var now = DateTimeOffset.UtcNow;
        var today = ClinicTime.Date(now);
        var site = await db.Sites.OrderBy(s => s.Name).FirstAsync();
        var care = await db.CareAssignments.Where(a => a.Role == CareRole.Assigned && a.To == null)
            .Join(db.Patients, a => a.PatientId, p => p.Id, (a, p) => new { a.DoctorId, Patient = p }).OrderBy(x => x.Patient.ClinicNumber).ToListAsync();
        string[] reasons = ["Demo. Ask how the new plan is going.", "Demo. Repeat blood pressure.", "Demo. Check that the referral was received."];
        (string Specialty, string Destination)[] places =
            [("Dermatology", "Example Hospital, Dermatology"), ("Physiotherapy", "Example Physiotherapy Centre"), ("Cardiology", "Example Hospital, Cardiology")];
        foreach (var (x, i) in care.Select((x, i) => (x, i)))
        {
            // Every other patient has agreed to be emailed. Nothing leaves this machine without a mail server.
            x.Patient.AllowsEmail = i % 2 == 0 && x.Patient.Email is not null;
            if (i % 2 == 0)
                db.Add(new FollowUp
                {
                    PatientId = x.Patient.Id, SiteId = site.Id, Reason = reasons[i / 2 % 3], DueOn = today.AddDays(i * 3 - 8), ResponsibleId = x.DoctorId, CreatedBy = x.DoctorId, CreatedAt = now.AddDays(-20),
                });
            if (i % 3 != 0) continue;
            var (specialty, destination) = places[i / 3 % 3];
            var referral = new Referral
            {
                PatientId = x.Patient.Id, SiteId = site.Id, AuthorId = x.DoctorId, Specialty = specialty, Destination = destination,
                Urgency = i % 4 == 0 ? ReferralUrgency.Urgent : ReferralUrgency.Routine, WrittenAt = now.AddDays(-i - 2),
                Letter = "Dear colleague,\n\nDemo letter. Thank you for seeing this patient.\n\nYours sincerely,",
            }.Begin();
            if (i >= 6) referral.Send("By post", x.DoctorId, now.AddDays(-i - 1));
            if (i >= 12) referral.Book(today.AddDays(i), x.DoctorId, now.AddDays(-3));
            if (i >= 18) referral.Close("Demo. Advice received and filed.", x.DoctorId, now.AddDays(-1));
            db.Add(referral);
        }
        var (subject, body) = Message.Compose(MessageKind.AskToCall, site.Name, site.Phone, null);
        var failed = new Message
        {
            PatientId = care[0].Patient.Id, SiteId = site.Id, Kind = MessageKind.AskToCall, Recipient = care[0].Patient.Email!, Subject = subject, Body = body, CreatedBy = care[0].DoctorId, CreatedAt = now.AddDays(-1),
        };
        failed.Finish(MessageStatus.Failed, now.AddDays(-1), "The mail server could not be reached or refused it.");
        db.Add(failed);
        await db.SaveChangesAsync();
    }

    /// <summary>Invented tests with invented ranges, and orders at every step.</summary>
    private static async Task AddLabsAsync(ClinicDb db)
    {
        LabTest Sample(string name, string? unit = null, decimal? low = null, decimal? high = null) => new() { Name = name, Unit = unit, Low = low, High = high, IsSample = true };
        LabTest[] tests =
        [
            Sample("Demoglobin", "g/L", 100, 200), Sample("Samplate", "umol/L", 10, 50), Sample("Fictose", "mmol/L", 2.5m, 7.5m),
            Sample("Mockium", "mmol/L", 30, 60), Sample("Testerol", "mmol/L", null, 6), Sample("Placebo culture"),
        ];
        db.AddRange(tests);

        var nurse = await db.Users.Where(u => u.Role == Role.Nurse).Select(u => u.Id).FirstAsync();
        var visits = await (from c in db.Consultations
                            join u in db.Users on c.ClinicianId equals u.Id
                            join a in db.Appointments on c.AppointmentId equals a.Id
                            where u.Role == Role.Doctor && c.CompletedAt != null
                            orderby c.StartedAt descending
                            select new { Visit = c, a.SiteId }).Take(24).ToListAsync();
        var random = new Random(2026);
        foreach (var (x, i) in visits.Select((x, i) => (x, i)))
        {
            var (doctor, at) = (x.Visit.ClinicianId, x.Visit.CompletedAt!.Value);
            LabTest[] asked = [tests[i % 5], tests[(i + 1) % 5], .. i % 4 == 3 ? new[] { tests[5] } : []];
            var order = LabOrder.Place(Guid.NewGuid(), x.Visit.PatientId, x.SiteId, x.Visit.Id, doctor, i % 5 == 1 ? LabPriority.Urgent : LabPriority.Routine,
                "Demo order", asked, doctor, at);
            db.Add(order);
            // The newest are waiting for a sample. The oldest have been released.
            if (i < 4) continue;
            order.Collect(nurse, at.AddMinutes(10));
            if (i < 8) continue;
            order.Enter([.. order.Items.Select(item => (Item: item, Test: asked.Single(t => t.Id == item.TestId))).Select(p => p.Test.Unit is null
                ? new NewResult(p.Item, p.Test, null, "Nothing grown (demo result)", null)
                : new NewResult(p.Item, p.Test, Math.Round(((p.Test.Low ?? 3) + p.Test.High!.Value) / 2 * (0.4m + random.Next(13) / 10m), 1), null, null))], nurse, at.AddHours(2));
            if (i < 14) continue;
            order.Review("Demo comment. Seen.", doctor, at.AddHours(3));
            if (i >= 17) order.Release("Demo message. Your results are back. Please call if you have questions.", doctor, at.AddHours(3));
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Invented prices, and invoices at every stage. The latest visits are left to invoice.</summary>
    private static async Task AddBillingAsync(ClinicDb db)
    {
        Service Offer(string code, string name, decimal price, decimal? vat = null) => new() { Code = code, Name = name, Price = price, VatPercent = vat };
        var services = new Dictionary<AppointmentType, Service>
        {
            [AppointmentType.Consultation] = Offer("CONS", "Consultation, up to 30 minutes", 85m), [AppointmentType.FollowUp] = Offer("FUP", "Follow-up visit", 55m),
            [AppointmentType.Procedure] = Offer("PROC", "Minor procedure", 140m), [AppointmentType.HealthCheck] = Offer("HC", "Health check", 120m),
        };
        var report = Offer("REP", "Report for an employer or insurer", 62.50m, 20m);
        db.AddRange(services.Values);
        db.Add(report);

        var by = await db.Users.Where(u => u.Role == Role.Billing).Select(u => u.Id).FirstAsync();
        var visits = await db.Appointments.Where(a => a.Status == AppointmentStatus.Completed).OrderBy(a => a.Start).ToListAsync();
        var invoices = visits.SkipLast(8).Select((visit, i) =>
        {
            // Some are dated back, so that there are overdue ones to chase.
            var invoice = new Invoice { PatientId = visit.PatientId, SiteId = visit.SiteId, AppointmentId = visit.Id, CreatedAt = visit.End.AddDays(i % 6 == 5 ? -40 : 0) };
            invoice.SetLines(i % 5 == 4 ? [(services[visit.Type], 1), (report, 1)] : [(services[visit.Type], 1)]);
            return invoice;
        }).OrderBy(x => x.CreatedAt).ToList();
        db.AddRange(invoices);
        // Saved as drafts first, because the database locks the lines of an issued invoice.
        await db.SaveChangesAsync();

        foreach (var (invoice, i) in invoices.Select((x, i) => (x, i)).Where(x => x.i % 9 != 8))
        {
            var at = invoice.CreatedAt;
            invoice.Issue(i - i / 9 + 1, by, at);
            if (i % 3 == 2) continue;
            invoice.Pay(new Payment
            {
                InvoiceId = invoice.Id, PatientId = invoice.PatientId, Amount = i % 4 == 3 ? 20m : invoice.Total, IsRefund = false,
                Method = i % 2 == 0 ? PaymentMethod.Card : PaymentMethod.BankTransfer, Date = ClinicTime.Date(at), RecordedBy = by, RecordedAt = at,
            });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Invented medicines, so that nothing here can be mistaken for medical advice.</summary>
    private static async Task AddMedicinesAsync(ClinicDb db)
    {
        Medication Sample(string name, string strength, string form, params string[] groups) =>
            new() { Name = name, Strength = strength, Form = form, AllergyGroups = groups, IsSample = true };
        Medication[] medicines =
        [
            Sample("Samplicillin", "250 mg", "capsules", "penicillin"), Sample("Samplicillin", "500 mg", "capsules", "penicillin"),
            Sample("Demoprofen", "200 mg", "tablets", "ibuprofen"), Sample("Fictapine", "5 mg", "tablets"), Sample("Placebolol", "50 mg", "tablets"),
            Sample("Exemplazole", "20 mg", "capsules"), Sample("Testamol", "500 mg", "tablets"), Sample("Mocksalbine", "100 micrograms", "inhaler"),
        ];
        db.AddRange(medicines);

        var visits = await db.Consultations.Join(db.Users.Where(u => u.Role == Role.Doctor), c => c.ClinicianId, u => u.Id, (c, _) => c)
            .Join(db.Patients.Where(p => p.AllergyStatus != AllergyStatus.NotRecorded), c => c.PatientId, p => p.Id, (c, _) => c)
            .Where(c => c.CompletedAt != null).OrderBy(c => c.StartedAt).ToListAsync();
        foreach (var (visit, i) in visits.Where((_, i) => i % 3 == 0).Select((v, i) => (v, i)))
        {
            var medicine = medicines[4 + i % 4]; // Only those that match no allergy.
            var repeats = i % 2 == 0 ? 3 : 0;
            var prescription = new Prescription
            {
                PatientId = visit.PatientId, PrescriberId = visit.ClinicianId, ConsultationId = visit.Id, IssuedAt = visit.CompletedAt!.Value,
                RepeatsAllowed = repeats, ReviewDate = repeats > 0 ? ClinicTime.Date(visit.StartedAt).AddDays(180) : null,
            };
            prescription.Items.Add(new PrescriptionItem
            {
                PrescriptionId = prescription.Id, PatientId = visit.PatientId, MedicationId = medicine.Id, Medicine = medicine.FullName,
                Dose = "1", Frequency = "Once a day", Route = "By mouth", DurationDays = 28, Quantity = "28",
            });
            db.Add(prescription);
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Notes for the finished visits. Invented text, not clinical guidance.</summary>
    private static async Task AddConsultationsAsync(ClinicDb db)
    {
        (string History, string Assessment, string Plan, string Diagnosis)[] notes =
        [
            ("Demo note. Cough for ten days, no fever at home.", "Likely viral cough.", "Rest and fluids. Return if no better in two weeks.", "Viral cough"),
            ("Demo note. Lower back pain after gardening.", "Muscle strain.", "Stay active. Review if it continues.", "Muscle strain"),
            ("Demo note. Here for a planned review. Feels well.", "Stable.", "Continue as before. Review in six months.", "Planned review"),
        ];
        var doctors = await db.Users.Where(u => u.Role == Role.Doctor).Select(u => u.Id).ToListAsync();
        var visits = await db.Appointments.Where(a => a.Status == AppointmentStatus.Completed).OrderBy(a => a.Start).ToListAsync();
        var random = new Random(2026);
        foreach (var (visit, i) in visits.Select((v, i) => (v, i)))
        {
            var (at, by, text) = (visit.Start, visit.ClinicianId, notes[i % notes.Length]);
            var isDoctor = doctors.Contains(by);
            var consultation = new Consultation { AppointmentId = visit.Id, PatientId = visit.PatientId, ClinicianId = by, StartedAt = at, CompletedAt = visit.End };
            var note = new ClinicalNote
            {
                ConsultationId = consultation.Id, PatientId = visit.PatientId, AuthorId = by, Type = isDoctor ? NoteType.Medical : NoteType.Nursing,
                History = isDoctor ? text.History : "Demo note. Routine check completed.", Assessment = isDoctor ? text.Assessment : null,
                Plan = isDoctor ? text.Plan : null, UpdatedAt = visit.End,
            };
            db.AddRange(consultation, note, new VitalSet
            {
                PatientId = visit.PatientId, AppointmentId = visit.Id, Systolic = 110 + random.Next(35), Diastolic = 65 + random.Next(20), Pulse = 58 + random.Next(30),
                Temperature = 36.2m + random.Next(10) / 10m, TakenBy = by, TakenAt = at,
            });
            if (isDoctor)
                db.Add(new Diagnosis
                {
                    ConsultationId = consultation.Id, PatientId = visit.PatientId, Description = text.Diagnosis, Certainty = Certainty.Confirmed, RecordedBy = by, RecordedAt = at,
                });
        }
        await db.SaveChangesAsync();
        // Signed afterwards, because the database locks diagnoses as soon as their note is signed.
        foreach (var note in await db.Notes.ToListAsync()) note.Sign(note.UpdatedAt);
        await db.SaveChangesAsync();
    }

    /// <summary>A week of finished visits, today at its current stage, and a week of bookings, all inside the rota.
    /// Days on which a clinician already has bookings are left alone, so running it again later fills the days that have come into view.</summary>
    private static async Task AddAppointmentsAsync(ClinicDb db)
    {
        string[] reasons = ["Medication review", "Skin check", "Blood pressure check", "Back pain", "Follow-up after tests", "Travel advice"];
        var now = DateTimeOffset.UtcNow;
        var today = ClinicTime.Date(now);
        var patients = await db.Patients.OrderBy(p => p.ClinicNumber).Select(p => p.Id).ToListAsync();
        var reception = await db.Users.Where(u => u.Role == Role.Receptionist).Select(u => u.Id).FirstAsync();
        var shifts = await db.Shifts.Where(s => s.Date >= today.AddDays(-7) && s.Date <= today.AddDays(7)
                && !db.Absences.Any(a => a.UserId == s.UserId && a.From <= s.Date && s.Date <= a.To))
            .OrderBy(s => s.Date).ThenBy(s => s.UserId).ToListAsync();
        var from = ClinicTime.StartOf(today.AddDays(-7));
        var booked = (await db.Appointments.Where(a => a.Start >= from).Select(a => new { a.ClinicianId, a.Start }).ToListAsync())
            .Select(a => (a.ClinicianId, ClinicTime.Date(a.Start))).ToHashSet();

        var random = new Random(2026);
        var turn = 0;
        foreach (var shift in shifts.Where(s => !booked.Contains((s.UserId, s.Date))))
        {
            for (var time = shift.Start; shift.Covers(time, time.AddMinutes(30)); time = time.AddMinutes(30))
            {
                if (random.Next(100) < 55) continue; // Leaves room to book.
                var start = ClinicTime.Moment(shift.Date, time)!.Value;
                var visit = new Appointment
                {
                    PatientId = patients[turn++ % patients.Count], ClinicianId = shift.UserId, SiteId = shift.SiteId, RoomId = shift.RoomId,
                    Start = start, End = start.AddMinutes(random.Next(2) == 0 ? 15 : 30),
                    Type = Enum.GetValues<AppointmentType>()[random.Next(4)], Reason = reasons[random.Next(reasons.Length)],
                };
                db.Add(visit);
                if (visit.End < now && random.Next(10) == 0) visit.MoveTo(AppointmentStatus.DidNotAttend, reception, start.AddMinutes(20));
                else Advance(visit, now, reception);
            }
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Invented people. NHS numbers are from the 999 test range and phone numbers from the range reserved for fiction.</summary>
    private static async Task AddPatientsAsync(ClinicDb db)
    {
        string[] first = ["Amara", "Daniel", "Sofia", "George", "Mei", "Callum", "Fatima", "Owen", "Ingrid", "Joseph", "Leila", "Arthur",
            "Nadia", "Patrick", "Rosa", "Samuel", "Yasmin", "Edward", "Chloe", "Victor", "Hannah", "Ravi", "Beatrice", "Luca"];
        string[] last = ["Okafor", "Hartley", "Marchetti", "Pemberton", "Lin", "Fraser", "Rahimi", "Prosser", "Dahl", "Mensah", "Haddad", "Winslow",
            "Kowalska", "Doyle", "Santos", "Adeyemi", "Karim", "Thornbury", "Bennett", "Novak", "Sinclair", "Menon", "Ashdown", "Ferrari"];
        string[] streets = ["Quay Road", "Linden Avenue", "Church Lane", "Station Terrace", "Orchard Close"];
        (string Condition, int Year, ConditionStatus Status)[] conditions =
            [("Asthma", 1998, ConditionStatus.Active), ("Hypertension", 2015, ConditionStatus.Active), ("Appendicectomy", 2009, ConditionStatus.Resolved),
             ("Type 2 diabetes", 2018, ConditionStatus.Active), ("Fractured wrist", 2021, ConditionStatus.Resolved)];
        (string Substance, string Reaction, Severity Severity)[] allergies =
            [("Penicillin", "Anaphylaxis", Severity.Severe), ("Latex", "Contact rash", Severity.Mild), ("Ibuprofen", "Wheezing", Severity.Moderate)];

        var random = new Random(2026); // Fixed, so every demo database is the same.
        var doctors = await db.Users.Where(u => u.Role == Role.Doctor).OrderBy(u => u.Email).Select(u => u.Id).ToListAsync();
        var (now, today) = (DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.Today));
        for (var i = 0; i < first.Length; i++)
        {
            var patient = new Patient
            {
                FirstName = first[i], LastName = last[i], Sex = i % 2 == 0 ? Sex.Female : Sex.Male,
                DateOfBirth = new DateOnly(1938 + random.Next(80), 1 + random.Next(12), 1 + random.Next(28)),
                NhsNumber = i % 6 == 5 ? null : Enumerable.Range(0, 10).Select(d => NhsNumber.Parse($"99900{i:D4}{d}")).FirstOrDefault(n => n is not null),
                Phone = $"07700 900{100 + i}", Email = $"{first[i]}.{last[i]}@example.com".ToLowerInvariant(),
                Address = $"{1 + random.Next(90)} {streets[i % streets.Length]}, Bristol", NextOfKinName = $"{first[(i + 7) % 24]} {last[i]}",
                NextOfKinPhone = $"07700 900{200 + i}", RegisteredAt = now.AddDays(-random.Next(30, 900)),
            };
            var doctor = doctors[i % doctors.Count];
            db.Add(patient);
            db.Add(new CareAssignment { PatientId = patient.Id, DoctorId = doctor, Role = CareRole.Assigned, From = today.AddDays(-400) });
            // Some have allergies, some have none, and some have not been asked.
            if (i % 3 == 0)
            {
                foreach (var a in allergies.Skip(i % 2).Take(1 + i % 4 / 2))
                    patient.Add(new Allergy
                    {
                        PatientId = patient.Id, Substance = a.Substance, Reaction = a.Reaction, Severity = a.Severity,
                        RecordedBy = doctor, RecordedAt = patient.RegisteredAt,
                    });
            }
            else if (i % 3 == 1) patient.RecordNoKnownAllergies();
            foreach (var c in conditions.Skip(i % 5).Take(i % 3))
                db.Add(new MedicalHistoryEntry
                {
                    PatientId = patient.Id, Condition = c.Condition, OnsetYear = c.Year, Status = c.Status, RecordedBy = doctor, RecordedAt = patient.RegisteredAt,
                });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Two sites, their rooms and the people who work there.</summary>
    private static async Task AddOrganisationAsync(ClinicDb db)
    {
        // Phone numbers are from the ranges Ofcom reserves for fiction.
        var harbour = new Site { Name = "Harbour Street", Address = "14 Harbour Street, Bristol, BS1 0AA", Phone = "0117 496 0110" };
        var millbrook = new Site { Name = "Millbrook", Address = "3 Mill Lane, Bath, BA1 0AA", Phone = "0117 496 0145" };
        foreach (var name in new[] { "Room 1", "Room 2" }) harbour.Rooms.Add(new Room { SiteId = harbour.Id, Name = name, Type = RoomType.Consulting });
        millbrook.Rooms.Add(new Room { SiteId = millbrook.Id, Name = "Surgery", Type = RoomType.Consulting });
        foreach (var site in new[] { harbour, millbrook }) site.Rooms.Add(new Room { SiteId = site.Id, Name = "Treatment room", Type = RoomType.Treatment });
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

        db.Add(new StaffAbsence
        {
            UserId = people["doctor2@clinic.example"].Id, From = Today.AddDays(10), To = Today.AddDays(14), Type = AbsenceType.AnnualLeave,
        });
        await db.SaveChangesAsync();
    }

    private static DateOnly Today => ClinicTime.Date(DateTimeOffset.UtcNow);

    /// <summary>From last month to two months ahead. Days that have a rota already are left alone.</summary>
    private static async Task AddRotaAsync(ClinicDb db)
    {
        var rooms = await (from r in db.Rooms join s in db.Sites on r.SiteId equals s.Id select new { r.Id, r.SiteId, Name = s.Name + ", " + r.Name }).ToDictionaryAsync(r => r.Name);
        var people = await db.Users.Where(u => u.Role == Role.Doctor || u.Role == Role.Nurse).ToDictionaryAsync(u => u.Email!, u => u.Id);
        var (first, last) = (Today.AddDays(-30), Today.AddDays(60));
        var done = (await db.Shifts.Where(s => s.Date >= first).Select(s => s.Date).Distinct().ToListAsync()).ToHashSet();
        void Shift(string email, string room, DateOnly date, int start, int end)
        {
            // Someone may have renamed a room since.
            if (rooms.TryGetValue(room, out var r)) db.Add(new RotaShift { UserId = people[email], SiteId = r.SiteId, RoomId = r.Id, Date = date, Start = new(start, 0), End = new(end, 0) });
        }
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            // Weekdays, plus every day in the coming week so that a demo always has a clinic running.
            var isOpen = day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) || (day >= Today && day < Today.AddDays(7));
            if (!isOpen || done.Contains(day)) continue;
            Shift("doctor@clinic.example", day.DayOfWeek is DayOfWeek.Thursday ? "Millbrook, Surgery" : "Harbour Street, Room 1", day, 9, 17);
            if (day.DayOfWeek is not DayOfWeek.Friday) Shift("doctor2@clinic.example", "Harbour Street, Room 2", day, 10, 18);
            Shift("nurse@clinic.example", "Harbour Street, Treatment room", day, 8, 16);
        }
        await db.SaveChangesAsync();
    }
}
