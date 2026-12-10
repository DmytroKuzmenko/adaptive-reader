using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Users;
using AdaptiveReader.Core.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class VocabularyItemConfiguration : IEntityTypeConfiguration<VocabularyItem>
{
    public void Configure(EntityTypeBuilder<VocabularyItem> builder)
    {
        builder.ToTable("vocabulary_items", t =>
        {
            t.HasCheckConstraint("CK_vocabulary_items_language", "\"Language\" IN ('de', 'en')");
            t.HasCheckConstraint("CK_vocabulary_items_status", "\"Status\" IN ('Learning', 'Known')");
        });

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Language)
            .IsRequired()
            .HasMaxLength(2)
            .HasConversion(language => language.ToCode(), code => DocumentLanguageExtensions.FromCode(code));
        builder.Property(i => i.Headword).IsRequired().HasMaxLength(HeadwordNormalizer.MaxLength);
        builder.Property(i => i.NormalizedHeadword).IsRequired().HasMaxLength(HeadwordNormalizer.MaxLength);
        builder.Property(i => i.Status).IsRequired().HasMaxLength(16).HasConversion<string>();
        builder.Property(i => i.CreatedAt).IsRequired();
        builder.Property(i => i.UpdatedAt).IsRequired();

        builder.HasOne<User>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(i => new { i.UserId, i.Language, i.NormalizedHeadword }).IsUnique();
        builder.HasMany(i => i.Encounters).WithOne().HasForeignKey(e => e.VocabularyItemId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class WordEncounterConfiguration : IEntityTypeConfiguration<WordEncounter>
{
    public void Configure(EntityTypeBuilder<WordEncounter> builder)
    {
        builder.ToTable("word_encounters");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.SurfaceForm).IsRequired().HasMaxLength(HeadwordNormalizer.MaxLength);
        builder.Property(e => e.SentenceText).IsRequired();
        builder.Property(e => e.DocumentTitle).IsRequired().HasMaxLength(DocumentLimits.MaxTitleLength);
        builder.Property(e => e.Note).HasMaxLength(HeadwordNormalizer.MaxNoteLength);
        builder.Property(e => e.CreatedAt).IsRequired();

        // Deleting the document keeps the encounter with its snapshots and clears the references (MVP_SPEC S5).
        builder.HasOne<Sentence>().WithMany().HasForeignKey(e => e.SentenceId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Section>().WithMany().HasForeignKey(e => e.SectionId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Document>().WithMany().HasForeignKey(e => e.DocumentId).OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(e => new { e.VocabularyItemId, e.SentenceId })
            .IsUnique()
            .HasFilter("\"SentenceId\" IS NOT NULL");
        // The section payload lists the encounters of one section.
        builder.HasIndex(e => e.SectionId);
    }
}
