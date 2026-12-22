using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261222205514_AddDocumentWarning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "warning",
            table: "documents",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "warning",
            table: "documents");
    }
}
