namespace Clinic.Domain.Billing;

/// <summary>Something the clinic charges for. The price excludes VAT.</summary>
public sealed class Service : Entity, IAudited, IVersioned
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required decimal Price { get; set; }

    /// <summary>Null when exempt, which is not the same as a rate of 0%.</summary>
    public required decimal? VatPercent { get; set; }
    public bool IsActive { get; set; } = true;
    public uint Version { get; init; }
}

/// <summary>Worked out from what was issued, paid and credited, so it can never disagree with the money.</summary>
public enum InvoiceStatus { Draft, Issued, PartPaid, Paid, Credited, RefundDue }

/// <summary>Edited while a draft. Once issued, only payments, refunds and credit notes change what is owed.</summary>
public sealed class Invoice : Entity, IAudited, IPatientOwned, IVersioned
{
    /// <summary>Unless the organisation has chosen something else.</summary>
    public const int DaysToPay = 30;
    public const decimal MostAllowed = 1_000_000m;

    public required Guid PatientId { get; init; }
    public required Guid SiteId { get; init; }

    /// <summary>The visit being charged for, if there was one.</summary>
    public Guid? AppointmentId { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Given when issued, in order and without gaps.</summary>
    public int? Number { get; private set; }
    public DateTimeOffset? IssuedAt { get; private set; }
    public Guid? IssuedBy { get; private set; }
    public DateOnly? DueDate { get; private set; }

    /// <summary>Includes VAT.</summary>
    public decimal Total { get; private set; }
    public decimal Vat { get; private set; }

    /// <summary>Payments less refunds.</summary>
    public decimal Paid { get; private set; }
    public decimal Credited { get; private set; }
    public uint Version { get; init; }
    public List<InvoiceLine> Lines { get; } = [];
    public List<Payment> Payments { get; } = [];
    public List<CreditNote> CreditNotes { get; } = [];

    public string? Reference => Number is { } n ? $"INV-{n:D6}" : null;

    /// <summary>What the patient still owes. Below zero, the clinic owes the patient.</summary>
    public decimal Balance => Total - Credited - Paid;

    public InvoiceStatus Status =>
        IssuedAt is null ? InvoiceStatus.Draft
        : Balance < 0 ? InvoiceStatus.RefundDue
        : Credited > 0 && Credited == Total ? InvoiceStatus.Credited
        : Balance == 0 ? InvoiceStatus.Paid
        : Paid > 0 ? InvoiceStatus.PartPaid
        : InvoiceStatus.Issued;

    public bool IsOverdue(DateOnly today) => IssuedAt is not null && Balance > 0 && DueDate < today;

    /// <summary>Copies today's names and prices from the price list.</summary>
    public string? SetLines(IEnumerable<(Service Service, int Quantity)> lines)
    {
        if (IssuedAt is not null) return "An issued invoice cannot be edited. Use a credit note.";
        var next = lines.Select((l, i) => new InvoiceLine
        {
            InvoiceId = Id, Position = i, ServiceId = l.Service.Id, Description = l.Service.Name, Quantity = l.Quantity,
            UnitPrice = l.Service.Price, VatPercent = l.Service.VatPercent,
        }).ToList();
        if (next.Sum(l => l.Net + l.Vat) > MostAllowed) return "This total is too large. Check the quantities.";
        Lines.Clear();
        Lines.AddRange(next);
        (Vat, Total) = (Lines.Sum(l => l.Vat), Lines.Sum(l => l.Net + l.Vat));
        return null;
    }

    public string? Issue(int number, Guid by, DateTimeOffset at, int daysToPay = DaysToPay)
    {
        if (IssuedAt is not null) return "This invoice has already been issued.";
        if (Lines.Count == 0) return "Add at least one service.";
        (Number, IssuedBy, IssuedAt, DueDate) = (number, by, at, ClinicTime.Date(at).AddDays(daysToPay));
        return null;
    }

    /// <returns>Why the payment is not allowed, or null once added.</returns>
    public string? Pay(Payment payment)
    {
        if (IssuedAt is null) return "Issue the invoice before recording a payment.";
        if (Balance <= 0) return "Nothing is owed on this invoice.";
        if (payment.Amount > Balance) return $"This is more than the {Money.Show(Balance)} owed.";
        Paid += payment.Amount;
        Payments.Add(payment);
        return null;
    }

    /// <summary>Money given back, or the correction of a payment recorded by mistake.</summary>
    public string? Refund(Payment refund)
    {
        if (refund.Amount > Paid) return Paid == 0 ? "Nothing has been paid on this invoice." : $"This is more than the {Money.Show(Paid)} paid.";
        Paid -= refund.Amount;
        Payments.Add(refund);
        return null;
    }

    public string? Credit(Guid id, int number, decimal amount, string reason, Guid by, DateTimeOffset at)
    {
        if (IssuedAt is null) return "A draft can be edited or deleted. It does not need a credit note.";
        var left = Total - Credited;
        if (amount > left) return left == 0 ? "This invoice is already fully credited." : $"This is more than the {Money.Show(left)} left to credit.";
        // The VAT in the same proportion. Taken from running totals, so that several notes always add up to the invoice's VAT.
        decimal VatIn(decimal credited) => Money.Round(Vat * credited / Total);
        CreditNotes.Add(new CreditNote
        {
            Id = id, InvoiceId = Id, PatientId = PatientId, Number = number, Amount = amount, Vat = VatIn(Credited + amount) - VatIn(Credited), Reason = reason, IssuedBy = by, At = at,
        });
        Credited += amount;
        return null;
    }
}

/// <summary>The words and price as issued. Later changes to the price list do not alter it.</summary>
public sealed class InvoiceLine : Entity
{
    public required Guid InvoiceId { get; init; }
    public required int Position { get; init; }
    public required Guid ServiceId { get; init; }
    public required string Description { get; init; }
    public required int Quantity { get; init; }
    public required decimal UnitPrice { get; init; }
    public required decimal? VatPercent { get; init; }

    public decimal Net => Quantity * UnitPrice;

    /// <summary>Rounded to the penny on each line, so the lines always add up to the total.</summary>
    public decimal Vat => Money.Round(Net * (VatPercent ?? 0) / 100);
}

public enum PaymentMethod { Cash, Card, BankTransfer, Cheque }

/// <summary>Never changed. A payment recorded by mistake is reversed with a refund and its reason.</summary>
public sealed class Payment : Entity, IAudited, IPatientOwned
{
    public required Guid InvoiceId { get; init; }
    public required Guid PatientId { get; init; }

    /// <summary>Always above zero. <see cref="IsRefund"/> says which way it went.</summary>
    public required decimal Amount { get; init; }
    public required bool IsRefund { get; init; }
    public required PaymentMethod Method { get; init; }
    public string? Reference { get; init; }

    /// <summary>Why it was refunded.</summary>
    public string? Reason { get; init; }

    /// <summary>The day the money moved, which can be before the day it was recorded.</summary>
    public required DateOnly Date { get; init; }
    public required Guid RecordedBy { get; init; }
    public required DateTimeOffset RecordedAt { get; init; }
}

/// <summary>Reduces what was charged. Never changed.</summary>
public sealed class CreditNote : Entity, IAudited, IPatientOwned
{
    public required Guid InvoiceId { get; init; }
    public required Guid PatientId { get; init; }
    public required int Number { get; init; }

    /// <summary>Includes <see cref="Vat"/>.</summary>
    public required decimal Amount { get; init; }
    public required decimal Vat { get; init; }
    public required string Reason { get; init; }
    public required Guid IssuedBy { get; init; }
    public required DateTimeOffset At { get; init; }

    public string Reference => $"CN-{Number:D6}";
}

/// <summary>A finished visit that will not be charged for, so it leaves the list of visits to invoice.</summary>
public sealed class NoCharge : Entity, IAudited, IPatientOwned
{
    public required Guid AppointmentId { get; init; }
    public required Guid PatientId { get; init; }
    public required string Reason { get; init; }
    public required Guid By { get; init; }
    public required DateTimeOffset At { get; init; }
}

public static class Money
{
    private static readonly System.Globalization.CultureInfo Uk = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

    /// <summary>Half a penny rounds up, as people expect on a bill.</summary>
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static string Show(decimal amount) => amount.ToString("£#,##0.00;-£#,##0.00", Uk);
}
