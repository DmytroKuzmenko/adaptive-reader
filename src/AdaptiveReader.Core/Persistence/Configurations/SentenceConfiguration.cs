using AdaptiveReader.Core.Library;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class SentenceConfiguration : IEntityTypeConfiguration<Sentence>
{
    public void Configure(EntityTypeBuilder<Sentence> builder)
    {
        builder.ToTable("sentences", t =>
        {
            t.HasCheckConstraint("CK_sentences_order", "\"Order\" >= 0");
            t.HasCheckConstraint("CK_sentences_paragraph_index", "\"ParagraphIndex\" >= 0");
        });

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Order).IsRequired();
        builder.Property(s => s.ParagraphIndex).IsRequired();
        builder.Property(s => s.Text).IsRequired();

        builder.HasOne(s => s.Section)
            .WithMany(section => section.Sentences)
            .HasForeignKey(s => s.SectionId)
            .OnDelete(DeleteBehavior.Cascade);

        // Also serves lookups by SectionId (leading column), so no separate SectionId index is created.
        builder.HasIndex(s => new { s.SectionId, s.Order }).IsUnique();
    }
}
