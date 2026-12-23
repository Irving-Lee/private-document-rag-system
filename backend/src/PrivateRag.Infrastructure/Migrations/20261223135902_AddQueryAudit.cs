using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261223135902_AddQueryAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "query_audit",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                timestamp_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                conversation_id = table.Column<Guid>(type: "uuid", nullable: true),
                question = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                filters = table.Column<string>(type: "jsonb", nullable: false),
                retrieved_chunk_ids = table.Column<string>(type: "jsonb", nullable: false),
                model_used = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                was_cloud_call = table.Column<bool>(type: "boolean", nullable: false),
                search_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                found = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_query_audit", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "query_audit_documents",
            columns: table => new
            {
                query_audit_id = table.Column<Guid>(type: "uuid", nullable: false),
                document_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_query_audit_documents", x => new { x.query_audit_id, x.document_id });
                table.ForeignKey(
                    name: "FK_query_audit_documents_query_audit_query_audit_id",
                    column: x => x.query_audit_id,
                    principalTable: "query_audit",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_query_audit_timestamp",
            table: "query_audit",
            column: "timestamp_utc");

        migrationBuilder.CreateIndex(
            name: "ix_query_audit_documents_document",
            table: "query_audit_documents",
            column: "document_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "query_audit_documents");

        migrationBuilder.DropTable(
            name: "query_audit");
    }
}
