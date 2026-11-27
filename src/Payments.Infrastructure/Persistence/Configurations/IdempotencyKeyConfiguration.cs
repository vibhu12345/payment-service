using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payments.Infrastructure.Idempotency;

namespace Payments.Infrastructure.Persistence.Configurations;

internal sealed class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
{
    public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
    {
        builder.ToTable("IdempotencyKeys");
        builder.HasKey(k => new { k.Scope, k.Key });   // a second insert of the same pair fails at once
        builder.Property(k => k.Scope).HasMaxLength(300);
        builder.Property(k => k.Key).HasMaxLength(200);
        builder.Property(k => k.RequestHash).HasMaxLength(64).IsFixedLength().IsUnicode(false).IsRequired();
        builder.Property(k => k.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(k => k.ResponseContentType).HasMaxLength(200);
        builder.Property(k => k.ResponseLocation).HasMaxLength(2000);
        builder.HasIndex(k => k.CompletedAt);   // for a clean-up job that deletes old keys
    }
}
