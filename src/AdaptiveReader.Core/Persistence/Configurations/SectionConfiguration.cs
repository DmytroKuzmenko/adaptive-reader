using AdaptiveReader.Core.Library;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class SectionConfiguration : IEntityTypeConfiguration<Section>
{
    public void Configure(EntityTypeBuilder<Section> builder)
    {
        builder.ToTable("sections", t => t.HasCheckConstraint("CK_sections_order", "\"Order\" >= 0"));

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Order).IsRequired();
        builder.Property(s => s.Title).IsRequired().HasMaxLength(DocumentLimits.MaxTitleLength);

        builder.HasOne(s => s.Document)
            .WithMany(d => d.Sections)
            .HasForeignKey(s => s.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.DocumentId, s.Order }).IsUnique();
    }
}
