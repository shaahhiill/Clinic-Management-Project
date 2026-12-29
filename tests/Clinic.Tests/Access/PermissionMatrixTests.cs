using Clinic.Domain.Access;
using static Clinic.Domain.Access.Permission;

namespace Clinic.Tests.Access;

/// <summary>Checks the parts of the table in Docs/Rules.md where a mistake would do the most harm.</summary>
public sealed class PermissionMatrixTests
{
    private static Role[] RolesWith(Permission permission) =>
        [.. Enum.GetValues<Role>().Where(r => PermissionMatrix.Allows(r, permission))];

    [Theory]
    [InlineData(PrescriptionsWrite, Role.Doctor)]
    [InlineData(MedicalNotesWrite, Role.Doctor)]
    [InlineData(LabsRelease, Role.Doctor)]
    [InlineData(NursingNotesWrite, Role.Nurse)]
    [InlineData(StockWrite, Role.Nurse)]
    [InlineData(PortalInvite, Role.Receptionist)]
    [InlineData(InvoicesWrite, Role.Billing)]
    [InlineData(AuditRead, Role.Admin)]
    [InlineData(UsersManage, Role.Admin)]
    [InlineData(SettingsManage, Role.Admin)]
    [InlineData(EmergencyAccessReview, Role.Admin)]
    [InlineData(AiAssist, Role.Doctor)]
    [InlineData(PortalView, Role.Patient)]
    public void Belongs_to_one_role_only(Permission permission, Role role) => Assert.Equal([role], RolesWith(permission));

    [Theory]
    [InlineData(NotesRead)]
    [InlineData(ClinicalHistoryRead)]
    [InlineData(VitalsRead)]
    [InlineData(PrescriptionsRead)]
    [InlineData(LabsRead)]
    [InlineData(EmergencyAccessRequest)]
    public void Clinical_information_is_for_clinicians_only(Permission permission) =>
        Assert.Equal([Role.Doctor, Role.Nurse], RolesWith(permission));

    [Fact]
    public void Patients_have_no_staff_permissions() =>
        Assert.Equal([PortalView], PermissionMatrix.For(Role.Patient));

    [Fact]
    public void Every_permission_is_granted_to_someone() =>
        Assert.All(Enum.GetValues<Permission>(), p => Assert.NotEmpty(RolesWith(p)));

    [Fact]
    public void Anyone_who_can_write_can_also_read()
    {
        foreach (var write in Enum.GetValues<Permission>().Where(p => p.ToString().EndsWith("Write", StringComparison.Ordinal)))
        {
            if (!Enum.TryParse<Permission>(write.ToString().Replace("Write", "Read", StringComparison.Ordinal), out var read)) continue;
            Assert.All(RolesWith(write), role => Assert.True(PermissionMatrix.Allows(role, read), $"{role}: {write} without {read}"));
        }
    }
}
