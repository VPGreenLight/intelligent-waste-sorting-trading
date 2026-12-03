using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using Ecolink.Domain.Constants;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module15_Governance;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class GovernanceValidatorTests
{
    // ═════════ Governance: lý do (BR-ADM-03) ═════════
    [Theory]
    [InlineData(0, false)]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void LockOrUnlock_Reason_Length10To500(int len, bool valid)
        => IsValid(new LockOrUnlockAccountValidator(), new LockOrUnlockAccountRequest { IsLocked = true, Reason = Str(len) }).Should().Be(valid);

    [Theory]
    [InlineData(0, false)]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void Deactivate_Reason_Length10To500(int len, bool valid)
        => IsValid(new DeactivateAccountValidator(), new DeactivateAccountRequest { Reason = Str(len) }).Should().Be(valid);

    private readonly UpdateStaffStatusValidator _status = new();

    [Theory]
    [InlineData("Active", true)]
    [InlineData("suspended", true)]
    [InlineData(" Deactivated ", true)]
    [InlineData("Locked", false)]
    [InlineData("", false)]
    public void StaffStatus_Status_Rules(string status, bool valid)
    {
        var m = new UpdateStaffStatusRequest { Status = status, Reason = "Ly do du dai" };
        Has(_status, m, nameof(m.Status)).Should().Be(!valid);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void StaffStatus_Reason_Boundary(int len, bool expectError)
    {
        var m = new UpdateStaffStatusRequest { Status = "Active", Reason = Str(len) };
        Has(_status, m, nameof(m.Reason)).Should().Be(expectError);
    }

    // ───── CreateStaffAccountValidator ─────
    private readonly CreateStaffAccountValidator _create = new();
    private static CreateStaffAccountRequest NewStaff() => new() { FullName = "Nguyen Van A", Email = "staff@ecolink.vn" };

    [Fact] public void CreateStaff_Valid_Passes() => IsValid(_create, NewStaff()).Should().BeTrue();

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    public void CreateStaff_FullName_Length3To100(int len, bool expectError)
    {
        var m = NewStaff(); m.FullName = Str(len);
        Has(_create, m, nameof(m.FullName)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("abc", true)]
    [InlineData("a@b.vn", false)]
    public void CreateStaff_Email_Rules(string email, bool expectError)
    {
        var m = NewStaff(); m.Email = email;
        Has(_create, m, nameof(m.Email)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("1234567", true)]
    [InlineData("12345678", false)]
    public void CreateStaff_InitialPassword_Min8WhenProvided(string? pw, bool expectError)
    {
        var m = NewStaff(); m.InitialPassword = pw;
        Has(_create, m, nameof(m.InitialPassword)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    public void CreateStaff_Username_MaxLength(int len, bool expectError)
    {
        var m = NewStaff(); m.Username = Str(len);
        Has(_create, m, nameof(m.Username)).Should().Be(expectError);
    }

    [Fact]
    public void CreateStaff_InitialPermissions_ValidCodesAndAliases_Pass()
    {
        var m = NewStaff();
        m.InitialPermissions = new List<string> { StaffPermissions.ReviewAi, "blog.write", "gift.manage" };
        IsValid(_create, m).Should().BeTrue();
    }

    [Fact]
    public void CreateStaff_InitialPermissions_UnknownCode_Fails()
    {
        var m = NewStaff();
        m.InitialPermissions = new List<string> { StaffPermissions.ReviewAi, "HACK_EVERYTHING" };
        Has(_create, m, nameof(m.InitialPermissions)).Should().BeTrue();
    }

    [Fact]
    public void CreateStaff_NullPermissions_IsAllowed()
    {
        var m = NewStaff(); m.InitialPermissions = null;
        IsValid(_create, m).Should().BeTrue();
    }

    // ───── UpdateStaffAccountValidator ─────
    private readonly UpdateStaffAccountValidator _upd = new();

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    public void UpdateStaff_FullName_Length(int len, bool expectError)
    {
        var m = new UpdateStaffAccountRequest { FullName = Str(len) };
        Has(_upd, m, nameof(m.FullName)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("   ", false)]
    [InlineData("1234567", true)]
    [InlineData("12345678", false)]
    public void UpdateStaff_ResetPassword_Min8WhenProvided(string? pw, bool expectError)
    {
        var m = new UpdateStaffAccountRequest { FullName = "Nguyen A", ResetTemporaryPassword = pw };
        Has(_upd, m, nameof(m.ResetTemporaryPassword)).Should().Be(expectError);
    }

    // ───── UpdateStaffPermissionsValidator ─────
    private readonly UpdateStaffPermissionsValidator _perm = new();

    [Fact]
    public void UpdatePermissions_AllValid_Passes()
        => IsValid(_perm, new UpdateStaffPermissionsRequest { Permissions = StaffPermissions.AllCodes.ToList() }).Should().BeTrue();

    [Fact]
    public void UpdatePermissions_Empty_IsAllowed()
        => IsValid(_perm, new UpdateStaffPermissionsRequest { Permissions = new() }).Should().BeTrue();

    [Fact]
    public void UpdatePermissions_UnknownCode_Fails()
        => IsValid(_perm, new UpdateStaffPermissionsRequest { Permissions = new() { "NOPE" } }).Should().BeFalse();

    /// <summary>
    /// Permissions = null (JSON "permissions": null) phải trả lỗi validation chứ không được ném NullReferenceException.
    /// Rule hiện tại: .NotNull().Must(perms => perms.All(...)) – với CascadeMode mặc định (Continue) thì Must vẫn chạy khi null.
    /// Nếu test này FAIL bằng NullReferenceException thì đó là bug thật trong validator (xem ghi chú bàn giao).
    /// </summary>
    [Fact]
    public void UpdatePermissions_Null_ReturnsValidationError_NotException()
    {
        var m = new UpdateStaffPermissionsRequest { Permissions = null! };
        var act = () => _perm.Validate(m);
        act.Should().NotThrow();
        act().IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void UpdatePermissions_Reason_MaxLength(int len, bool expectError)
    {
        var m = new UpdateStaffPermissionsRequest { Permissions = new(), Reason = Str(len) };
        Has(_perm, m, nameof(m.Reason)).Should().Be(expectError);
    }

    // ───── Check-in / out ─────
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void StaffCheckIn_ShiftNote(object? note, bool valid)
    {
        var text = note is int n ? Str(n) : (string?)note;
        IsValid(new StaffCheckInValidator(), new StaffCheckInRequest { ShiftNote = text }).Should().Be(valid);
        IsValid(new StaffCheckOutValidator(), new StaffCheckOutRequest { ShiftNote = text }).Should().Be(valid);
    }
}
