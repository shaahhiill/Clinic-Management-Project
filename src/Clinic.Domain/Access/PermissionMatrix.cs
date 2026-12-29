using System.Collections.Frozen;
using static Clinic.Domain.Access.Permission;

namespace Clinic.Domain.Access;

/// <summary>The permission table in Docs/Rules.md. Change both together.</summary>
public static class PermissionMatrix
{
    private static readonly FrozenDictionary<Role, FrozenSet<Permission>> Granted =
        new Dictionary<Role, Permission[]>
        {
            [Role.Admin] =
            [
                DemographicsRead, AppointmentsRead, InvoicesRead, ServicesRead, ServicesWrite, StockRead,
                OrganisationRead, OrganisationWrite, CareTeamRead, CareTeamWrite, EmergencyAccessReview,
                MessagesRead, ReportsOperational, ReportsAppointments, ReportsFinancial,
                SettingsManage, UsersManage, AuditRead,
            ],
            [Role.Doctor] =
            [
                DemographicsRead, DemographicsWrite, AllergiesRead, AllergiesWrite,
                ClinicalHistoryRead, ClinicalHistoryWrite, AdminDocumentsRead,
                AppointmentsRead, AppointmentsWrite, VitalsRead, VitalsWrite, NotesRead, MedicalNotesWrite,
                PrescriptionsRead, PrescriptionsWrite, LabsRead, LabsWrite, LabsRelease,
                FollowUpDatesRead, ReferralsRead, ReferralsWrite, StockRead, OrganisationRead,
                CareTeamRead, EmergencyAccessRequest, MessagesRead, MessagesWrite, ReportsClinical, AiAssist,
            ],
            [Role.Nurse] =
            [
                DemographicsRead, DemographicsWrite, AllergiesRead, AllergiesWrite,
                ClinicalHistoryRead, ClinicalHistoryWrite, AdminDocumentsRead,
                AppointmentsRead, AppointmentsWrite, VitalsRead, VitalsWrite, NotesRead, NursingNotesWrite,
                PrescriptionsRead, LabsRead, LabsWrite,
                FollowUpDatesRead, ReferralsRead, ReferralsWrite, StockRead, StockWrite, OrganisationRead,
                CareTeamRead, EmergencyAccessRequest, MessagesRead, MessagesWrite, ReportsClinical,
            ],
            [Role.Receptionist] =
            [
                DemographicsRead, DemographicsWrite, AllergiesRead, AdminDocumentsRead, AdminDocumentsWrite,
                AppointmentsRead, AppointmentsWrite, AppointmentsOverrideRota, FollowUpDatesRead,
                InvoicesRead, PaymentsWrite, OrganisationRead, CareTeamRead, CareTeamWrite, PortalInvite,
                MessagesRead, MessagesWrite, ReportsAppointments,
            ],
            [Role.Billing] =
            [
                DemographicsRead, AdminDocumentsRead, AppointmentsRead, InvoicesRead, InvoicesWrite,
                PaymentsWrite, ServicesRead, ServicesWrite, MessagesRead, MessagesWrite, ReportsFinancial,
            ],
            [Role.Patient] = [PortalView],
        }.ToFrozenDictionary(x => x.Key, x => x.Value.ToFrozenSet());

    public static bool Allows(Role role, Permission permission) => Granted[role].Contains(permission);

    public static IReadOnlySet<Permission> For(Role role) => Granted[role];

    /// <summary>Administrators can change who has access, so they must use an authenticator app.</summary>
    public static bool RequiresAuthenticator(Role role) => role is Role.Admin;
}
