using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261220074231_InitialSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "documents",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                original_file_name = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                stored_file_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                content_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                extension = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                file_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                doc_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                tags = table.Column<List<string>>(type: "text[]", nullable: false),
                document_date = table.Column<DateOnly>(type: "date", nullable: true),
                page_count = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                error_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                quarantine_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                processed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_documents", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "document_chunks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                document_id = table.Column<Guid>(type: "uuid", nullable: false),
                chunk_index = table.Column<int>(type: "integer", nullable: false),
                text_content = table.Column<string>(type: "text", nullable: false),
                character_count = table.Column<int>(type: "integer", nullable: false),
                start_offset = table.Column<int>(type: "integer", nullable: false),
                end_offset = table.Column<int>(type: "integer", nullable: false),
                page_start = table.Column<int>(type: "integer", nullable: false),
                page_end = table.Column<int>(type: "integer", nullable: false),
                section_path = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                token_count = table.Column<int>(type: "integer", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_document_chunks", x => x.id);
                table.ForeignKey(
                    name: "FK_document_chunks_documents_document_id",
                    column: x => x.document_id,
                    principalTable: "documents",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "document_pages",
            columns: table => new
            {
                document_id = table.Column<Guid>(type: "uuid", nullable: false),
                page_number = table.Column<int>(type: "integer", nullable: false),
                extracted_text = table.Column<string>(type: "text", nullable: false),
                extraction_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ocr_confidence = table.Column<double>(type: "double precision", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_document_pages", x => new { x.document_id, x.page_number });
                table.ForeignKey(
                    name: "FK_document_pages_documents_document_id",
                    column: x => x.document_id,
                    principalTable: "documents",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ux_document_chunks_document_id_chunk_index",
            table: "document_chunks",
            columns: new[] { "document_id", "chunk_index" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_documents_created_at_utc",
            table: "documents",
            column: "created_at_utc");

        migrationBuilder.CreateIndex(
            name: "ix_documents_tags",
            table: "documents",
            column: "tags")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "ux_documents_content_hash",
            table: "documents",
            column: "content_hash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "document_chunks");

        migrationBuilder.DropTable(
            name: "document_pages");

        migrationBuilder.DropTable(
            name: "documents");
    }
}
