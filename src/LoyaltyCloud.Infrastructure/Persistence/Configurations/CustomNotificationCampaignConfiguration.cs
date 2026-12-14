using LoyaltyCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LoyaltyCloud.Infrastructure.Persistence.Configurations;

internal sealed class CustomNotificationCampaignConfiguration : IEntityTypeConfiguration<CustomNotificationCampaign>
{
    public void Configure(EntityTypeBuilder<CustomNotificationCampaign> builder)
    {
        builder.ToTable("CustomNotificationCampaigns");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.Name).HasMaxLength(120).IsRequired();
        builder.Property(c => c.Title).HasMaxLength(80).IsRequired();
        builder.Property(c => c.ShortMessage).HasMaxLength(40).IsRequired();
        builder.Property(c => c.LongMessage).HasMaxLength(500).IsRequired();
        builder.Property(c => c.AudienceType).HasMaxLength(50).IsRequired();
        builder.Property(c => c.TargetingJson).HasColumnType("nvarchar(max)");
        builder.Property(c => c.AudienceSummaryJson).HasColumnType("nvarchar(max)");
        builder.Property(c => c.CreatedByOperatorId).HasMaxLength(100);
        builder.Property(c => c.RequestId).HasMaxLength(100);
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(50).IsRequired();
        builder.Property(c => c.FailureReason).HasMaxLength(1000);

        builder.Property(c => c.ScheduledAtUtc).HasColumnType("datetime2(3)");
        builder.Property(c => c.DisplayUntilUtc).HasColumnType("datetime2(3)");
        builder.Property(c => c.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(c => c.StartedAt).HasColumnType("datetime2(3)");
        builder.Property(c => c.CompletedAt).HasColumnType("datetime2(3)");
        builder.Property(c => c.CancelledAt).HasColumnType("datetime2(3)");

        builder.HasIndex(c => new { c.TenantId, c.Status });
        builder.HasIndex(c => new { c.TenantId, c.ScheduledAtUtc });
        builder.HasIndex(c => new { c.TenantId, c.CreatedAt });
        builder.HasIndex(c => new { c.TenantId, c.Status, c.ScheduledAtUtc });
        builder.HasIndex(c => new { c.TenantId, c.RequestId }).IsUnique().HasFilter("[RequestId] IS NOT NULL");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(c => c.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
