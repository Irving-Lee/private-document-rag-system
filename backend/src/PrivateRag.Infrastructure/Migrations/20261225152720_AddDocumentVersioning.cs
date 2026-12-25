using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261225152720_AddDocumentVersioning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "superseded_by_id",
            table: "documents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "version",
            table: "documents",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.CreateIndex(
            name: "ix_documents_original_file_name",
            table: "documents",
            column: "original_file_name");

        migrationBuilder.CreateIndex(
            name: "IX_documents_superseded_by_id",
            table: "documents",
            column: "superseded_by_id",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_documents_documents_superseded_by_id",
            table: "documents",
            column: "superseded_by_id",
            principalTable: "documents",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_documents_documents_superseded_by_id",
            table: "documents");

        migrationBuilder.DropIndex(
            name: "ix_documents_original_file_name",
            table: "documents");

        migrationBuilder.DropIndex(
            name: "IX_documents_superseded_by_id",
            table: "documents");

        migrationBuilder.DropColumn(
            name: "superseded_by_id",
            table: "documents");

        migrationBuilder.DropColumn(
            name: "version",
            table: "documents");
    }
}
