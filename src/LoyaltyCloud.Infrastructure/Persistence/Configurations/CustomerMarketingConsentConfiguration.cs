using LoyaltyCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LoyaltyCloud.Infrastructure.Persistence.Configurations;

internal sealed class CustomerMarketingConsentConfiguration : IEntityTypeConfiguration<CustomerMarketingConsent>
{
    public void Configure(EntityTypeBuilder<CustomerMarketingConsent> builder)
    {
        builder.ToTable("CustomerMarketingConsents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Source).HasMaxLength(80).IsRequired();
        builder.Property(x => x.PolicyVersion).HasMaxLength(80).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.CustomerId }).IsUnique();
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomerMarketingConsentEventConfiguration : IEntityTypeConfiguration<CustomerMarketingConsentEvent>
{
    public void Configure(EntityTypeBuilder<CustomerMarketingConsentEvent> builder)
    {
        builder.ToTable("CustomerMarketingConsentEvents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Source).HasMaxLength(80).IsRequired();
        builder.Property(x => x.PolicyVersion).HasMaxLength(80).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.CustomerId, x.OccurredAtUtc });
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}
