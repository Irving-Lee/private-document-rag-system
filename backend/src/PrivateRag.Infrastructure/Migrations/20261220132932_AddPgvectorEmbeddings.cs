using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivateRag.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261220132932_AddPgvectorEmbeddings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "context_header",
            table: "document_chunks",
            type: "character varying(1024)",
            maxLength: 1024,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "embedded_text_hash",
            table: "document_chunks",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "embedding_models",
            columns: table => new
            {
                model_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                dimensions = table.Column<int>(type: "integer", nullable: false),
                normalization = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_embedding_models", x => x.model_id);
            });

        // pgvector (ADR-0002, ADR-0008 D4). The vector type must exist before the column is
        // declared. On managed or shared databases the extension is often created once by a
        // superuser instead; IF NOT EXISTS makes this statement a no-op then.
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS vector;");

        // chunk_embeddings is not part of the EF Core model: EF Core has no pgvector type
        // mapping, so the table is accessed through ChunkEmbeddingStore (raw SQL).
        migrationBuilder.Sql(
            """
            CREATE TABLE chunk_embeddings (
                id uuid NOT NULL,
                chunk_id uuid NOT NULL,
                model_id character varying(128) NOT NULL,
                dimensions integer NOT NULL,
                embedding vector(1024) NOT NULL,
                embedded_at timestamp with time zone NOT NULL,
                CONSTRAINT pk_chunk_embeddings PRIMARY KEY (id),
                CONSTRAINT fk_chunk_embeddings_document_chunks_chunk_id FOREIGN KEY (chunk_id)
                    REFERENCES document_chunks (id) ON DELETE CASCADE,
                CONSTRAINT fk_chunk_embeddings_embedding_models_model_id FOREIGN KEY (model_id)
                    REFERENCES embedding_models (model_id) ON DELETE CASCADE,
                CONSTRAINT ck_chunk_embeddings_dimensions CHECK (dimensions = 1024)
            );
            CREATE UNIQUE INDEX ux_chunk_embeddings_chunk_id_model_id ON chunk_embeddings (chunk_id, model_id);
            CREATE INDEX ix_chunk_embeddings_model_id ON chunk_embeddings (model_id);
            CREATE INDEX ix_chunk_embeddings_embedding_hnsw ON chunk_embeddings
                USING hnsw (embedding vector_cosine_ops) WITH (m = 16, ef_construction = 64);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Dropping the table removes its indexes. The vector extension is shared and is left
        // in place; drop it manually if nothing else uses it.
        migrationBuilder.Sql("DROP TABLE IF EXISTS chunk_embeddings;");

        migrationBuilder.DropTable(
            name: "embedding_models");

        migrationBuilder.DropColumn(
            name: "context_header",
            table: "document_chunks");

        migrationBuilder.DropColumn(
            name: "embedded_text_hash",
            table: "document_chunks");
    }
}
