using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payments.Domain.Payments;

namespace Payments.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.RequestId).HasMaxLength(Payment.MaxRequestIdLength).IsRequired();
        // The unique index is what makes idempotency safe across servers and restarts.
        builder.HasIndex(p => p.RequestId).IsUnique();

        builder.Property(p => p.RequestHash).HasMaxLength(64).IsFixedLength().IsUnicode(false).IsRequired();
        builder.Property(p => p.CustomerId).HasMaxLength(Payment.MaxCustomerIdLength).IsRequired();
        builder.HasIndex(p => new { p.CustomerId, p.CreatedAt });   // "payments for a customer" queries

        builder.Property(p => p.AccountType).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Fee).HasPrecision(18, 2);
        builder.Property(p => p.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
        builder.Property(p => p.CreatedAt).IsRequired();
    }
}
