using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdaptiveReader.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVocabulary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vocabulary_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Headword = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NormalizedHeadword = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vocabulary_items", x => x.Id);
                    table.CheckConstraint("CK_vocabulary_items_language", "\"Language\" IN ('de', 'en')");
                    table.CheckConstraint("CK_vocabulary_items_status", "\"Status\" IN ('Learning', 'Known')");
                    table.ForeignKey(
                        name: "FK_vocabulary_items_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "word_encounters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VocabularyItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    SentenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    SurfaceForm = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SentenceText = table.Column<string>(type: "text", nullable: false),
                    DocumentTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_word_encounters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_word_encounters_documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_word_encounters_sections_SectionId",
                        column: x => x.SectionId,
                        principalTable: "sections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_word_encounters_sentences_SentenceId",
                        column: x => x.SentenceId,
                        principalTable: "sentences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_word_encounters_vocabulary_items_VocabularyItemId",
                        column: x => x.VocabularyItemId,
                        principalTable: "vocabulary_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_vocabulary_items_UserId_Language_NormalizedHeadword",
                table: "vocabulary_items",
                columns: new[] { "UserId", "Language", "NormalizedHeadword" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_word_encounters_DocumentId",
                table: "word_encounters",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_word_encounters_SectionId",
                table: "word_encounters",
                column: "SectionId");

            migrationBuilder.CreateIndex(
                name: "IX_word_encounters_SentenceId",
                table: "word_encounters",
                column: "SentenceId");

            migrationBuilder.CreateIndex(
                name: "IX_word_encounters_VocabularyItemId_SentenceId",
                table: "word_encounters",
                columns: new[] { "VocabularyItemId", "SentenceId" },
                unique: true,
                filter: "\"SentenceId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "word_encounters");

            migrationBuilder.DropTable(
                name: "vocabulary_items");
        }
    }
}
