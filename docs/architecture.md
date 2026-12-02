# Architecture

## Current Phase 0 architecture

Phase 0 contains a simple local development architecture:

- Next.js frontend
- ASP.NET Core Web API backend
- PostgreSQL 16 in Docker Compose

```mermaid
flowchart LR
    Browser[Browser] --> Frontend[Next.js frontend<br/>localhost:3000]
    Frontend --> Api[ASP.NET Core Web API<br/>localhost:5000]
    Api --> Db[(PostgreSQL 16<br/>Docker Compose<br/>localhost:5433)]
