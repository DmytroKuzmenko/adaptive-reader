using AdaptiveReader.Core.Library;
using AdaptiveReader.Core.Speech;
using AdaptiveReader.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AdaptiveReader.Core.Persistence.Configurations;

public sealed class AudioClipConfiguration : IEntityTypeConfiguration<AudioClip>
{
    public void Configure(EntityTypeBuilder<AudioClip> builder)
    {
        builder.ToTable("audio_clips");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.CacheKey).IsRequired().HasMaxLength(64);
        builder.Property(c => c.Language)
            .IsRequired()
            .HasMaxLength(2)
            .HasConversion(language => language.ToCode(), code => DocumentLanguageExtensions.FromCode(code));
        builder.Property(c => c.Text).IsRequired().HasMaxLength(SpeechService.MaxTextLength);
        builder.Property(c => c.Provider).IsRequired().HasMaxLength(50);
        builder.Property(c => c.Model).IsRequired().HasMaxLength(100);
        builder.Property(c => c.Voice).IsRequired().HasMaxLength(100);
        builder.Property(c => c.ContentType).IsRequired().HasMaxLength(50);
        builder.Property(c => c.Data).IsRequired();
        builder.Property(c => c.CreatedAt).IsRequired();

        builder.HasIndex(c => c.CacheKey).IsUnique();
        // Usage per user and month (S16). A deleted user keeps the shared clip.
        builder.HasIndex(c => new { c.CreatedByUserId, c.CreatedAt });
        builder.HasOne<User>().WithMany().HasForeignKey(c => c.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
    }
}
