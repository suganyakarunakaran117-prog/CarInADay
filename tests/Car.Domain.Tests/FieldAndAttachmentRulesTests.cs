using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.Common;
using static Car.Domain.Tests.TestCars;

namespace Car.Domain.Tests;

/// <summary>FR-01, FR-02, FR-03, FR-04 (field editability) and FR-50/FR-55 (attachment rules).</summary>
public class FieldAndAttachmentRulesTests
{
    [Fact]
    public void FR01_US01_Create_requires_title_description_source_severity_and_plant()
    {
        var result = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", new CarFieldUpdate(), Initiator, Now);
        Assert.Equal(ErrorCodes.FieldsMissing, result.Error?.Code);
        Assert.Equal(["description", "plant", "severity", "source", "title"], result.Error!.FieldErrors!.Keys.Order());
    }

    [Fact]
    public void FR01_Create_records_the_initiator_and_starts_in_Draft()
    {
        var result = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", CompleteDraft(), Initiator, Now);
        Assert.Equal(CarStatus.Draft, result.Value.Status);
        Assert.Equal(InitiatorId, result.Value.InitiatorId);
        Assert.Contains(result.Value.DomainEvents, e => e is CarCreated);
    }

    [Fact]
    public void Users_without_a_CAR_role_cannot_create()
    {
        var result = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", CompleteDraft(), NoRole, Now);
        Assert.Equal(ErrorCodes.WorkflowForbidden, result.Error?.Code);
    }

    [Fact]
    public void Title_longer_than_200_is_rejected()
    {
        var result = CorrectiveActionRequest.Create(Guid.NewGuid(), "CAR-2026-0100", CompleteDraft() with { Title = new string('x', 201) }, Initiator, Now);
        Assert.True(result.Error!.FieldErrors!.ContainsKey("title"));
    }

    [Fact]
    public void FR02_Only_the_creator_edits_a_Draft_and_changes_are_audited()
    {
        var car = NewDraft();
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.UpdateFields(new CarFieldUpdate { Title = "x" }, OtherInitiator, Now).Error?.Code);

        Assert.True(car.UpdateFields(new CarFieldUpdate { Title = "New title" }, Initiator, Now).IsSuccess);
        var change = Assert.Single(Assert.IsType<CarFieldsChanged>(Assert.Single(car.DomainEvents)).Changes);
        Assert.Equal(("title", "Weld porosity on frame batch AR-1042", "New title"), (change.Field, change.OldValue, change.NewValue));
    }

    [Fact]
    public void FR04_Root_cause_cannot_be_edited_during_Containment()
    {
        var car = InStatus(CarStatus.Containment);
        var result = car.UpdateFields(new CarFieldUpdate { RootCause = "too early" }, Owner, Now);
        Assert.Equal(ErrorCodes.FieldLocked, result.Error?.Code);
        Assert.Null(car.RootCause);
    }

    [Fact]
    public void FR04_Draft_fields_are_locked_after_opening()
    {
        var car = InStatus(CarStatus.Open);
        Assert.Equal(ErrorCodes.FieldLocked, car.UpdateFields(new CarFieldUpdate { Title = "x" }, Initiator, Now).Error?.Code);
    }

    [Fact]
    public void FR04_Only_assigned_owner_or_approver_records_containment()
    {
        var car = InStatus(CarStatus.Containment);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.UpdateFields(new CarFieldUpdate { ContainmentAction = "x" }, OtherOwner, Now).Error?.Code);
        Assert.True(car.UpdateFields(new CarFieldUpdate { ContainmentAction = "Quarantine" }, Owner, Now).IsSuccess);
    }

    [Fact]
    public void Closed_CAR_is_read_only()
    {
        var car = InStatus(CarStatus.Closed);
        Assert.Equal(ErrorCodes.ReadOnly, car.UpdateFields(new CarFieldUpdate { VerificationNotes = "x" }, Approver, Now).Error?.Code);
    }

    [Fact]
    public void FR03_Only_an_approver_reassigns_the_owner_and_it_is_audited()
    {
        var car = InStatus(CarStatus.Containment);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.ReassignOwner(OtherOwnerId, Owner, Now).Error?.Code);
        Assert.True(car.ReassignOwner(OtherOwnerId, Approver, Now).IsSuccess);
        Assert.Equal(OtherOwnerId, car.OwnerId);
        Assert.IsType<CarOwnerReassigned>(Assert.Single(car.DomainEvents));
    }

    // ---------------------------------------------------------------- attachments

    private static Attachment NewAttachment(CorrectiveActionRequest car, Guid by) =>
        Attachment.Create(Guid.NewGuid(), car.Id, "photo.jpg", "image/jpeg", 1024, new string('a', 64), $"{car.Id:N}/{Guid.NewGuid():N}", by, Now);

    [Fact]
    public void Initiator_assigned_owner_and_approver_can_add_others_cannot()
    {
        var car = InStatus(CarStatus.Containment);
        Assert.True(car.CanAddAttachment(Initiator).IsSuccess);
        Assert.True(car.CanAddAttachment(Owner).IsSuccess);
        Assert.True(car.CanAddAttachment(Approver).IsSuccess);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.CanAddAttachment(OtherOwner).Error?.Code);
        Assert.Equal(ErrorCodes.WorkflowForbidden, car.CanAddAttachment(OtherInitiator).Error?.Code);
    }

    [Fact]
    public void FR50_At_most_20_active_attachments_removed_ones_do_not_count()
    {
        var car = InStatus(CarStatus.Open);
        for (var i = 0; i < AttachmentRules.MaxActivePerCar; i++)
        {
            Assert.True(car.AddAttachment(NewAttachment(car, OwnerId), Owner, Now).IsSuccess);
        }
        Assert.Equal(ErrorCodes.FileLimitReached, car.AddAttachment(NewAttachment(car, OwnerId), Owner, Now).Error?.Code);

        Assert.True(car.RemoveAttachment(car.Attachments.First().Id, Owner, Now).IsSuccess);
        Assert.True(car.AddAttachment(NewAttachment(car, OwnerId), Owner, Now).IsSuccess); // 20 active again
    }

    [Fact]
    public void FR55_Remove_is_soft_and_only_by_uploader_or_approver()
    {
        var car = InStatus(CarStatus.Open);
        var attachment = NewAttachment(car, InitiatorId);
        car.AddAttachment(attachment, Initiator, Now);

        Assert.Equal(ErrorCodes.WorkflowForbidden, car.RemoveAttachment(attachment.Id, Owner, Now).Error?.Code);
        Assert.True(car.RemoveAttachment(attachment.Id, Approver, Now).IsSuccess);
        Assert.True(attachment.IsDeleted);
        Assert.Contains(car.Attachments, a => a.Id == attachment.Id); // kept for audit
    }

    [Theory]
    [InlineData(CarStatus.Closed)]
    [InlineData(CarStatus.Cancelled)]
    public void FR55_Attachments_are_read_only_once_final(CarStatus final)
    {
        var car = InStatus(final);
        Assert.Equal(ErrorCodes.ReadOnly, car.CanAddAttachment(Approver).Error?.Code);
    }

    [Theory]
    [InlineData("../../etc/passwd.pdf", "passwd.pdf")]
    [InlineData(@"C:\temp\evil<>.pdf", "evil.pdf")]
    [InlineData("report.pdf", "report.pdf")]
    [InlineData("   ", "file")]
    public void File_names_are_cleaned_for_display_only(string raw, string expected) =>
        Assert.Equal(expected, AttachmentRules.SanitizeFileName(raw));

    [Theory]
    [InlineData("a.jpg", true)]
    [InlineData("a.JPEG", true)]
    [InlineData("a.heic", true)]
    [InlineData("a.csv", true)]
    [InlineData("a.exe", false)]
    [InlineData("a.pdf.exe", false)]
    [InlineData("a.docm", false)]
    [InlineData("noextension", false)]
    public void FR51_Extension_allow_list(string name, bool allowed) =>
        Assert.Equal(allowed, AttachmentRules.TryGetAllowedType(name, out _));
}
