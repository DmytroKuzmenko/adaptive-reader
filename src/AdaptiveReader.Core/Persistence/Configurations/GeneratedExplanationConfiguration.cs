using AdaptiveReader.Core.Explanations;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class GeneratedExplanationConfiguration : IEntityTypeConfiguration<GeneratedExplanation>
{
    public void Configure(EntityTypeBuilder<GeneratedExplanation> builder)
    {
        builder.ToTable("generated_explanations");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.CacheKey).IsRequired().HasMaxLength(64);
        builder.Property(e => e.Kind).IsRequired().HasMaxLength(16).HasConversion<string>();
        builder.Property(e => e.TargetLanguage)
            .IsRequired()
            .HasMaxLength(2)
            .HasConversion(language => language.ToCode(), code => DocumentLanguageExtensions.FromCode(code));
        builder.Property(e => e.ExplanationLanguage).IsRequired().HasMaxLength(10);
        builder.Property(e => e.SelectedText).IsRequired();
        builder.Property(e => e.ContextText).IsRequired();
        builder.Property(e => e.Result).IsRequired().HasColumnType("jsonb");
        builder.Property(e => e.Provider).IsRequired().HasMaxLength(50);
        builder.Property(e => e.Model).IsRequired().HasMaxLength(100);
        builder.Property(e => e.PromptVersion).IsRequired().HasMaxLength(20);
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.EstimatedCostUsd).HasPrecision(12, 6);

        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        // Sentence-local: deleting the document (and so its sentences) deletes its explanations (MVP_SPEC S5).
        builder.HasOne<Sentence>().WithMany().HasForeignKey(e => e.SentenceId).OnDelete(DeleteBehavior.Cascade);
        // Newest row per key: the lookup is (UserId, CacheKey) ordered by CreatedAt descending.
        builder.HasIndex(e => new { e.UserId, e.CacheKey, e.CreatedAt }).IsDescending(false, false, true);
    }
}
