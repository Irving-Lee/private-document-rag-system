using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261221110257_AddEmbeddingProgress : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "chunk_count",
            table: "documents",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "embedded_chunk_count",
            table: "documents",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "embedding_model_id",
            table: "documents",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "chunk_count",
            table: "documents");

        migrationBuilder.DropColumn(
            name: "embedded_chunk_count",
            table: "documents");

        migrationBuilder.DropColumn(
            name: "embedding_model_id",
            table: "documents");
    }
}
