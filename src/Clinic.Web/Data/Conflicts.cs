using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Clinic.Web.Data;

/// <summary>Turns a refusal by the database into an answer the user can act on. The database is the last word on
/// clashes, because two requests can both pass a check in code and only one can be saved.</summary>
public sealed class Conflicts : IExceptionHandler
{
    private const string EditedMeanwhile =
        "Someone else changed this while you were working on it. Nothing was saved. Reload to see their changes.";

    private static readonly Dictionary<string, string> Messages = new()
    {
        ["email_index"] = "Someone already has an account with this email.",
        ["user_name_index"] = "Someone already has an account with this email.",
        ["ix_site_name"] = "There is already a site with this name.",
        ["ix_room_site_id_name"] = "This site already has a room with this name.",
        ["ix_patient_nhs_number"] = "Another patient already has this NHS number.",
        ["ex_care_assignment_assigned"] = "Someone else has just assigned a doctor. Reload to see who.",
        ["pk_prescription"] = "This prescription has already been issued.",
        ["ix_repeat_issue_prescription_id_number"] = "This repeat has already been issued. Reload to see it.",
        ["ix_service_code"] = "Another service already has this code.",
        ["ix_invoice_appointment_id"] = "This visit already has an invoice. Open it from the patient's billing page.",
        ["ix_no_charge_appointment_id"] = "This visit is already marked as not charged.",
        ["pk_invoice"] = "This invoice has already been created.",
        ["pk_payment"] = "This payment has already been recorded.",
        ["pk_credit_note"] = "This credit note has already been issued.",
        ["ix_stock_item_site_id_medication_id"] = "This site already keeps this medicine. Record a delivery instead.",
        ["ix_stock_batch_item_id_number"] = "Someone has just added this batch. Reload to see it.",
        ["pk_stock_movement"] = "This has already been recorded.",
        ["ck_stock_batch_quantity"] = "There is not enough left in this batch. Reload to see how much there is.",
        ["ix_patient_account_patient_id"] = "This patient already has an account.",
        ["ix_patient_account_user_id"] = "This email address already belongs to another account.",
        ["pk_referral"] = "This referral has already been saved.",
        ["pk_follow_up"] = "This follow-up has already been saved.",
        ["pk_message"] = "This message has already been sent.",
        ["pk_lab_order"] = "These tests have already been ordered.",
        ["ix_consultation_appointment_id"] = "This consultation has already been started. Reload to open it.",
        ["ix_clinical_note_consultation_id_author_id"] = "Your note is open somewhere else. Reload to see it.",
        ["ex_appointment_clinician"] = "This clinician is already booked at that time. Choose another time.",
        ["ex_appointment_room"] = "This room is already booked at that time. Choose another room or time.",
        ["ex_rota_shift_person"] = "This person already has a shift that overlaps. Nothing was added.",
        ["ex_staff_absence_person"] = "This person already has an absence that overlaps.",
    };

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var message = exception switch
        {
            DbUpdateConcurrencyException => EditedMeanwhile,
            DbUpdateException { InnerException: PostgresException e } => For(e),
            PostgresException e => For(e),
            _ => null,
        };
        if (message is null) return false;
        await Results.Problem(message, statusCode: StatusCodes.Status409Conflict).ExecuteAsync(httpContext);
        return true;
    }

    private static string? For(PostgresException e) => e.ConstraintName is { } name ? Messages.GetValueOrDefault(name) : null;
}
