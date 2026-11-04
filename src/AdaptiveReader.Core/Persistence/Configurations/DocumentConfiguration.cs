using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable("documents", t =>
        {
            t.HasCheckConstraint("CK_documents_language", "\"Language\" IN ('de', 'en')");
            t.HasCheckConstraint("CK_documents_word_count", "\"WordCount\" >= 0");
        });

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Title).IsRequired().HasMaxLength(DocumentLimits.MaxTitleLength);
        builder.Property(d => d.Language)
            .IsRequired()
            .HasMaxLength(2)
            .HasConversion(language => language.ToCode(), code => DocumentLanguageExtensions.FromCode(code));
        builder.Property(d => d.NormalizedText).IsRequired();
        builder.Property(d => d.ContentHash).IsRequired().HasMaxLength(64);
        builder.Property(d => d.WordCount).IsRequired();
        builder.Property(d => d.CreatedAt).IsRequired();

        builder.HasOne<User>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(d => new { d.UserId, d.ContentHash }).IsUnique();
    }
}
