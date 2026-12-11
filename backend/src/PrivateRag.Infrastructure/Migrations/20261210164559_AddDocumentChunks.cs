using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261210164559_AddDocumentChunks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "document_chunks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                document_id = table.Column<Guid>(type: "uuid", nullable: false),
                chunk_index = table.Column<int>(type: "integer", nullable: false),
                text_content = table.Column<string>(type: "text", nullable: false),
                character_count = table.Column<int>(type: "integer", nullable: false),
                start_character_index = table.Column<int>(type: "integer", nullable: false),
                end_character_index = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_document_chunks", x => x.id);
                table.ForeignKey(
                    name: "FK_document_chunks_documents_document_id",
                    column: x => x.document_id,
                    principalTable: "documents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_document_chunks_document_id",
            table: "document_chunks",
            column: "document_id");

        migrationBuilder.CreateIndex(
            name: "ux_document_chunks_document_id_chunk_index",
            table: "document_chunks",
            columns: new[] { "document_id", "chunk_index" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "document_chunks");
    }
}
