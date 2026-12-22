using AdaptiveReader.Core.Usage;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class AiCacheHitConfiguration : IEntityTypeConfiguration<AiCacheHit>
{
    public void Configure(EntityTypeBuilder<AiCacheHit> builder)
    {
        builder.ToTable("ai_cache_hits");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.Feature).IsRequired().HasMaxLength(20);
        builder.Property(h => h.Model).IsRequired().HasMaxLength(100);
        builder.Property(h => h.OccurredAt).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(h => h.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(h => new { h.UserId, h.OccurredAt });
    }
}
