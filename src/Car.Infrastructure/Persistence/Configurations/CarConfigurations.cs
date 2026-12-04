using Car.Domain.Attachments;
using Car.Domain.Cars;
using Car.Domain.History;
using Car.Domain.Notifications;
using Car.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Car.Infrastructure.Persistence.Configurations;

internal sealed class CarConfiguration : IEntityTypeConfiguration<CorrectiveActionRequest>
{
    public void Configure(EntityTypeBuilder<CorrectiveActionRequest> b)
    {
        b.ToTable("Cars");
        b.HasKey(c => c.Id);
        b.Property(c => c.Id).ValueGeneratedNever();
        b.Property(c => c.Number).HasMaxLength(20).IsRequired();
        b.HasIndex(c => c.Number).IsUnique();

        b.Property(c => c.Title).HasMaxLength(CarFields.TitleMax).IsRequired();
        b.Property(c => c.Description).HasMaxLength(CarFields.LongTextMax).IsRequired();
        b.Property(c => c.Source).HasConversion<string>().HasMaxLength(40);
        b.Property(c => c.Severity).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
        b.Property(c => c.Plant).HasMaxLength(CarFields.ShortTextMax).IsRequired();
        b.Property(c => c.Line).HasMaxLength(CarFields.ShortTextMax);
        b.Property(c => c.PartNumber).HasMaxLength(CarFields.ShortTextMax);
        b.Property(c => c.ContainmentAction).HasMaxLength(CarFields.LongTextMax);
        b.Property(c => c.RootCause).HasMaxLength(CarFields.LongTextMax);
        b.Property(c => c.CorrectiveActionPlan).HasMaxLength(CarFields.LongTextMax);
        b.Property(c => c.VerificationNotes).HasMaxLength(CarFields.LongTextMax);
        b.Property(c => c.DueDate).HasColumnType("date"); // plant-local date
        b.Property(c => c.RowVersion).IsRowVersion();

        b.HasOne<AppUser>().WithMany().HasForeignKey(c => c.InitiatorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(c => c.ApproverId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(c => c.Attachments).WithOne().HasForeignKey(a => a.CarId).OnDelete(DeleteBehavior.Restrict);
        b.Navigation(c => c.Attachments).HasField("_attachments").UsePropertyAccessMode(PropertyAccessMode.Field);

        b.Ignore(c => c.DomainEvents);
        b.Ignore(c => c.ActiveAttachmentCount);

        // Main queries: status, due date, owner, plant.
        b.HasIndex(c => c.Status);
        b.HasIndex(c => c.DueDate);
        b.HasIndex(c => c.OwnerId);
        b.HasIndex(c => c.Plant);
        b.HasIndex(c => c.CreatedAt);
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> b)
    {
        b.ToTable("Attachments");
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.Property(a => a.FileName).HasMaxLength(AttachmentRules.MaxFileNameLength).IsRequired();
        b.Property(a => a.ContentType).HasMaxLength(150).IsRequired();
        b.Property(a => a.Sha256).HasMaxLength(64).IsRequired();
        b.Property(a => a.StoredName).HasMaxLength(80).IsRequired();
        b.HasIndex(a => a.StoredName).IsUnique();
        b.HasIndex(a => a.CarId);
        b.Ignore(a => a.IsDeleted);
        b.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UploadedBy).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(a => a.DeletedBy).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CarHistoryConfiguration : IEntityTypeConfiguration<CarHistoryEntry>
{
    public void Configure(EntityTypeBuilder<CarHistoryEntry> b)
    {
        // Append-only. A database trigger (see migration AppendOnlyHistory) also blocks UPDATE/DELETE.
        b.ToTable("CarHistory", t => t.HasTrigger("TR_CarHistory_AppendOnly"));
        b.HasKey(h => h.Id);
        b.Property(h => h.Id).UseIdentityColumn();
        b.Property(h => h.Action).HasMaxLength(40).IsRequired();
        b.Property(h => h.FromStatus).HasConversion<string>().HasMaxLength(30);
        b.Property(h => h.ToStatus).HasConversion<string>().HasMaxLength(30);
        b.Property(h => h.Field).HasMaxLength(60);
        b.Property(h => h.Comment).HasMaxLength(CarFields.LongTextMax);
        b.HasOne<CorrectiveActionRequest>().WithMany().HasForeignKey(h => h.CarId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(h => h.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(h => new { h.CarId, h.Timestamp });
    }
}

internal sealed class OutboxConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.ToTable("OutboxMessages");
        b.HasKey(o => o.Id);
        b.Property(o => o.Id).ValueGeneratedNever();
        b.Property(o => o.EventType).HasMaxLength(40).IsRequired();
        b.Property(o => o.Channel).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(o => o.Recipient).HasMaxLength(256).IsRequired();
        b.Property(o => o.DedupKey).HasMaxLength(200).IsRequired();
        b.Property(o => o.LastError).HasMaxLength(1000);
        b.HasIndex(o => o.DedupKey).IsUnique();
        b.HasIndex(o => new { o.Status, o.NextAttemptAt });
    }
}

internal sealed class IdempotencyConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.ToTable("IdempotencyKeys");
        b.HasKey(i => new { i.UserId, i.Key });
        b.Property(i => i.Key).HasMaxLength(100);
    }
}
