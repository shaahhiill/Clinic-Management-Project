using Clinic.Domain.Billing;

namespace Clinic.Tests.Billing;

public sealed class InvoiceRuleTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Me = Guid.NewGuid();

    private static Service Of(decimal price, decimal? vat = null) => new() { Code = "X", Name = "Something", Price = price, VatPercent = vat };

    private static Invoice Issued(params (Service, int)[] lines)
    {
        var invoice = new Invoice { PatientId = Guid.NewGuid(), SiteId = Guid.NewGuid(), CreatedAt = Now };
        Assert.Null(invoice.SetLines(lines));
        Assert.Null(invoice.Issue(7, Me, Now));
        return invoice;
    }

    private static Payment Money(Invoice i, decimal amount, bool isRefund = false) => new()
    {
        InvoiceId = i.Id, PatientId = i.PatientId, Amount = amount, IsRefund = isRefund, Reason = isRefund ? "x" : null, Method = PaymentMethod.Cash,
        Date = new(2027, 1, 12), RecordedBy = Me, RecordedAt = Now,
    };

    private static string? Credit(Invoice i, decimal amount) => i.Credit(Guid.NewGuid(), 1, amount, "Wrong", Me, Now);

    [Fact]
    public void Totals_are_exact_to_the_penny_with_VAT_rounded_on_each_line()
    {
        // 3 x 0.35 = 1.05, and 5% of it is 0.0525. 10.10 at 5% is 0.505, which rounds up.
        var invoice = Issued((Of(0.35m, 5), 3), (Of(10.10m, 5), 1), (Of(0.10m), 3), (Of(1, 0), 1));
        Assert.Equal((0.56m, 13.01m), (invoice.Vat, invoice.Total));
        Assert.Equal(invoice.Total, invoice.Lines.Sum(l => l.Net + l.Vat));
    }

    [Fact]
    public void Status_follows_the_money()
    {
        var invoice = Issued((Of(100), 1));
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.NotNull(invoice.Pay(Money(invoice, 100.01m)));
        Assert.Null(invoice.Pay(Money(invoice, 40)));
        Assert.Equal((InvoiceStatus.PartPaid, 60m), (invoice.Status, invoice.Balance));
        Assert.NotNull(invoice.Pay(Money(invoice, 60.01m)));
        Assert.Null(invoice.Pay(Money(invoice, 60)));
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.NotNull(invoice.Pay(Money(invoice, 0.01m)));

        // Crediting something already paid means the clinic owes the patient.
        Assert.Null(Credit(invoice, 25));
        Assert.Equal((InvoiceStatus.RefundDue, -25m), (invoice.Status, invoice.Balance));
        Assert.Null(invoice.Refund(Money(invoice, 25, true)));
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.NotNull(invoice.Refund(Money(invoice, 75.01m, true)));
        Assert.NotNull(Credit(invoice, 75.01m));
    }

    [Fact]
    public void A_payment_recorded_by_mistake_can_be_reversed()
    {
        var invoice = Issued((Of(100), 1));
        invoice.Pay(Money(invoice, 100));
        Assert.Null(invoice.Refund(Money(invoice, 100, true)));
        Assert.Equal((InvoiceStatus.Issued, 100m), (invoice.Status, invoice.Balance));
    }

    [Fact]
    public void Credit_notes_carry_the_VAT_and_together_match_the_invoice()
    {
        var invoice = Issued((Of(10, 20), 1)); // 12.00, of which 2.00 is VAT.
        Assert.Null(Credit(invoice, 3.33m));
        Assert.Null(Credit(invoice, 3.33m));
        Assert.Null(Credit(invoice, 5.34m));
        Assert.Equal(InvoiceStatus.Credited, invoice.Status);
        Assert.Equal(2m, invoice.CreditNotes.Sum(c => c.Vat));
        Assert.NotNull(Credit(invoice, 0.01m));
    }

    [Fact]
    public void Issued_invoices_are_closed_to_edits_and_drafts_to_money()
    {
        var draft = new Invoice { PatientId = Guid.NewGuid(), SiteId = Guid.NewGuid(), CreatedAt = Now };
        Assert.NotNull(draft.Issue(1, Me, Now)); // Nothing on it.
        Assert.NotNull(draft.Pay(Money(draft, 1)));
        Assert.NotNull(Credit(draft, 1));
        var issued = Issued((Of(5), 1));
        Assert.NotNull(issued.SetLines([(Of(1), 1)]));
        Assert.NotNull(issued.Issue(8, Me, Now));
        Assert.Equal(("INV-000007", new DateOnly(2027, 2, 11)), (issued.Reference, issued.DueDate));
        Assert.False(issued.IsOverdue(new(2027, 2, 11)));
        Assert.True(issued.IsOverdue(new(2027, 2, 12)));
    }
}
