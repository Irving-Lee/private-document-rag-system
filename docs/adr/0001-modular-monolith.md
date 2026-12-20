# ADR-0001: Modular monolith with layered .NET projects

- Status: Accepted
- Date: 2026-12-20

## Context

Vault is a single-user, local-first application. The candidate architectures were a modular monolith, a set of microservices (for example separate ingestion, search and LLM services), and a single flat web project. The workloads are small and run on one machine; the main risk to manage is accidental coupling between document ingestion, retrieval and answer generation as the codebase grows.

## Decision

Build one deployable ASP.NET Core API organised as four projects with one-way dependencies:

| Project | Depends on | Responsibility |
|---|---|---|
| `PrivateRag.Domain` | nothing | Entities, aggregates and lifecycle rules (`Document`, `DocumentPage`, `DocumentChunk`) |
| `PrivateRag.Application` | Domain | Use-case abstractions, DTOs, validation, chunking, typed errors |
| `PrivateRag.Infrastructure` | Application, Domain | EF Core/PostgreSQL, file storage, PDF extraction, ingestion queue and worker |
| `PrivateRag.Api` | all | HTTP controllers, ProblemDetails mapping, hosted services, configuration |

The ingestion pipeline is reached through application interfaces (`IIngestionQueue`, `IDocumentProcessor`), so a future embedding/retrieval module can be added as another Application/Infrastructure module without changing the API layer.

## Consequences

Deployment and debugging stay simple and transactions are local. Project boundaries make later extraction into services possible, but enforcing boundaries relies on review (there are no per-module build gates beyond project references). A shared database schema means module-specific migrations need coordination if the system ever splits.
