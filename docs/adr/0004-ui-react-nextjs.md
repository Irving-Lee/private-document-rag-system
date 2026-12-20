# ADR-0004: UI technology – React with Next.js

- Status: Accepted
- Date: 2026-12-20

## Context

Vault needs a local web UI for upload, metadata entry, status monitoring and document inspection, with a chat/answer view planned later. Options were Blazor (same .NET language as the backend, server-rendered components) and a React single-page app served by Next.js.

## Decision

Use React 19 with Next.js (App Router, TypeScript). The UI talks to the API over HTTP with a small typed client (`frontend/src/lib/apiClient.ts`, `api.ts`, `documents.ts`); no state-management or component library is used. The API base URL comes from `NEXT_PUBLIC_API_BASE_URL` and CORS origins from the backend's `Cors:AllowedOrigins` setting.

## Consequences

A large ecosystem and familiar tooling for the portfolio audience, and the UI is fully decoupled from the API's hosting. Costs: two toolchains (Node and .NET), CORS configuration, and two CI jobs. The Blazor option would have reduced the stack but tied the UI to .NET rendering models.
