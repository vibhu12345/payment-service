using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payments.Infrastructure.Inbox;

namespace Payments.Infrastructure.Persistence.Configurations;

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("InboxMessages");
        builder.HasKey(m => new { m.Consumer, m.MessageId });   // a second delivery's commit fails on this key
        builder.Property(m => m.Consumer).HasMaxLength(100);
        builder.Property(m => m.MessageId).HasMaxLength(200);
        builder.Property(m => m.RequestHash).HasMaxLength(64).IsFixedLength().IsUnicode(false).IsRequired();
        builder.Property(m => m.Outcome).HasMaxLength(20).IsRequired();
        builder.HasIndex(m => m.HandledAt);   // for a clean-up job that deletes rows older than the redelivery window
    }
}
