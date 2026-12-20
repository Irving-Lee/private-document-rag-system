# ADR-0007: PDF text extraction library

- Status: Accepted
- Date: 2026-12-20

## Context

PDF extraction previously used `UglyToad.PdfPig 1.7.0-custom-5`, an unofficial, unversioned pre-release build. That creates supply-chain risk (no provenance, no coordinated security fixes) and made dependency updates unpredictable.

## Decision

Use the official `PdfPig` package (maintained by UglyToad), currently `0.1.16`, namespace `UglyToad.PdfPig`. Extraction runs per page so that `DocumentPage` rows and page ranges are produced; encrypted PDFs raise `PdfDocumentEncryptedException`, which the pipeline records as a failure with a reindex hint.

## Consequences

The dependency is versioned, published by the upstream maintainer and updated through normal NuGet tooling. Behavioural differences from the custom build are limited to text ordering details; scanned PDFs still yield no text and are marked `Failed`, with OCR left as future work.
