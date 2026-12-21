using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <summary>
/// Keyword side of hybrid search (ADR-0009, D1). The column is outside the EF model (like
/// <c>chunk_embeddings</c>): PostgreSQL recomputes the generated tsvector on every insert or
/// update, and EF simply never writes it.
/// </summary>
public partial class _20261221122140_AddChunkFullTextSearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE document_chunks ADD COLUMN search_vector tsvector " +
            "GENERATED ALWAYS AS (to_tsvector('english', coalesce(section_path, '') || ' ' || text_content)) STORED;");

        migrationBuilder.Sql(
            "CREATE INDEX ix_document_chunks_search_vector ON document_chunks USING gin (search_vector);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS ix_document_chunks_search_vector;");
        migrationBuilder.Sql("ALTER TABLE document_chunks DROP COLUMN IF EXISTS search_vector;");
    }
}
