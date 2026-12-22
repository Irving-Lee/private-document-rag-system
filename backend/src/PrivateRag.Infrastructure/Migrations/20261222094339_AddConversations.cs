using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261222094339_AddConversations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "conversations",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_conversations", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "conversation_messages",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                content = table.Column<string>(type: "text", nullable: false),
                search_query = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                found = table.Column<bool>(type: "boolean", nullable: false),
                model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                took_ms = table.Column<long>(type: "bigint", nullable: true),
                sources = table.Column<string>(type: "jsonb", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_conversation_messages", x => x.id);
                table.ForeignKey(
                    name: "FK_conversation_messages_conversations_conversation_id",
                    column: x => x.conversation_id,
                    principalTable: "conversations",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_conversation_messages_conversation_id_position",
            table: "conversation_messages",
            columns: new[] { "conversation_id", "position" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_conversations_updated_at",
            table: "conversations",
            column: "updated_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "conversation_messages");

        migrationBuilder.DropTable(
            name: "conversations");
    }
}
