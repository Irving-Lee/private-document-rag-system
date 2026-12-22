# ADR-0013: Local OCR and table extraction

- Status: Accepted (Phase 9)
- Relates to: [ADR-0003](0003-local-first-llm.md) (local-first), [ADR-0007](0007-pdf-library-pdfpig.md) (PdfPig), [ADR-0008](0008-structure-aware-chunking-and-embeddings.md) (structure-aware chunking), [ADR-0012](0012-rag-evaluation-harness.md) (evaluation harness)

## Context

Vault is built for the documents people actually have, and the most common of those are not plain text: scanned letters, photos of notices and PDFs with tables of premiums, excesses or payments. Until Phase 9 only `.txt`, `.md` and PDFs with a text layer could be ingested; a scanned PDF ended as `Failed` ("Scanned files need OCR, which is not available yet"). Vault's ingestion design (section 6.1) asks for OCR on pages without text with a stored confidence, a user warning when OCR is poor, and tables kept as Markdown-like text in one chunk. M3 "Real-world docs" starts with exactly this.

The whole system runs on one machine and never sends document text anywhere except loopback Ollama (ADR-0003). Any OCR must therefore be local, free, and available on Windows, macOS and Linux. PdfPig reads text layers but cannot rasterise pages, so a renderer is needed for OCR.

## Decisions

### D1 – Tesseract 5 as a local command-line tool

Tesseract is the standard offline, open-source OCR engine (Apache-2.0), packaged on every desktop OS (Windows installer, Homebrew, apt), and its TSV output gives word text, bounding boxes and confidence, which table detection needs anyway. The `Tesseract` NuGet package (5.2.0) ships Windows native binaries only, so it cannot serve Linux or macOS; calling the `tesseract` executable works the same everywhere.

- `TesseractOcrEngine` builds the arguments as a list (never through a shell): `tesseract IMAGE - -l LANG --psm N tsv`. Output goes to stdout; the image is a private temporary file that is deleted after OCR.
- `Ocr:ExecutablePath` (default `tesseract` on `PATH`) locates the tool. A missing tool raises `OcrUnavailableException`, which fails the document with installation instructions; the file is kept and can be reindexed.
- Each page has a timeout (`Ocr:TimeoutSecondsPerPage`, 120 s); the process tree is killed on expiry.
- `TesseractTsvParser` rebuilds lines from block/paragraph/line numbers and averages the word confidences.
- `GET /api/system/ocr-status` reports enabled, available, version and languages, and never a path.
- Cloud OCR and vision-language models were rejected: the first breaks local-first, the second is far too slow on CPU.

### D2 – PDFium rendering through PDFtoImage, behind an interface

`PdfiumPageRenderer` uses PDFtoImage 6.1.0 (`net11.0` target; Google's PDFium 160.0.8193 natives for linux-x64, linux-arm64, linux-musl, win32 and macOS, plus SkiaSharp), all permissive licences. Pages are rendered at `Ocr:RenderDpi` (default 200) and only when they need OCR. A spike on a 6-CPU ARM machine rendered an A4 page in 1.6 s including process start.

### D3 – Per-page routing: the text layer wins, OCR fills the gaps

A PDF page whose text layer has at least `Ocr:MinTextCharacters` (20) non-whitespace characters is used unchanged (`ExtractionMethod.Text`). Otherwise the page is rendered and OCR'd (`ExtractionMethod.Ocr`, with the mean word confidence). A normal PDF costs nothing extra. With `Ocr:Enabled=false` scanned pages stay empty and the document fails with a message that explains how to enable OCR.

### D4 – Images are one-page OCR documents

`.png`, `.jpg` and `.jpeg` are allowed upload types (they fail with the same clear message when OCR is disabled). Each image is page 1 with `Method = Ocr`.

### D5 – Tables: layout detection on word boxes, Markdown output

`TableDetector` (Application, pure functions) works on positioned words from either source: PdfPig word boxes for text-layer pages (in PDF points) and Tesseract TSV words for OCR pages (in pixels). Only ratios are used, so one algorithm serves both.

- Words are grouped into lines by vertical overlap (≥ 50 % of the smaller height); a line is split into cells where the horizontal gap is at least `Ocr:TableCellGapRatio` × page width (2.5 %) and 1.5 × the median word height.
- A table is a run of at least three consecutive lines (a header plus two rows; label/value pairs in letter headers are not tables) with the same cell count (2 to `Ocr:MaxTableColumns`, 8) whose cell starts align within two line heights. Up to `Ocr:MaxTableRows` (100) rows.
- Output: a Markdown pipe table with a header and `|---|` separator; `|` in cells is escaped. Cells are trimmed and whitespace-collapsed.
- A page with a detected table is rewritten in reading order (lines top to bottom) with tables as pipe tables. `StructureParser` already treats pipe lines as `TextBlockKind.Table` and `TextChunker` keeps table rows whole, so a table lands in one chunk with its header. Pages without tables keep the text layer exactly as before.
- Tables are detected per page; a table spanning a page break becomes two tables. Handwriting, checkboxes and multi-page merges are out of scope.

### D6 – Low OCR confidence is a visible warning, not a failure

Each OCR page stores its confidence (the column and `ExtractionMethod` already existed). When any OCR page is below `Ocr:LowConfidenceThreshold` (60), `Document.Warning` (new column, migration `AddDocumentWarning`) says: "Some pages were read with OCR at low confidence (lowest NN %). Check the original before relying on answers from these pages." The document stays `Ready`; the warning is cleared on reindex. The API returns `warning` in the document summary and content DTOs; the UI shows it in the list and the text preview and shows "OCR · 94 % confidence" per page.

### D7 – Configuration

`OcrOptions` (section `Ocr`, bound in `AddInfrastructure` so every host uses the same values, like `Chunking`): `Enabled` (true), `ExecutablePath`, `Languages` ("eng"), `PageSegmentationMode` (6), `RenderDpi` (200), `MinTextCharacters` (20), `TimeoutSecondsPerPage` (120), `MaxPages` (300), `LowConfidenceThreshold` (60), `TableDetectionEnabled` (true), `TableCellGapRatio` (0.025), `MaxTableColumns` (8), `MaxTableRows` (100), validated at startup. A document needing OCR on more than `MaxPages` pages fails with a message rather than running for an hour.

### D8 – Evaluation covers OCR and tables

`samples/eval/make_scanned.py` (PIL + reportlab, deterministic) generates an image-only rent-increase notice PDF, a text-layer premium/excess table PDF and a fleet table image. The golden set grows to 13 documents and 85 items, with categories `ocr` and `table`: amounts and dates from the scan, cell lookups, a lookup by column value ("which cover has an excess of 100 euro?"), plate lookups in the OCR'd table, a follow-up on the scan and one unanswerable question. Golden-set validation extracts scanned documents through the same extractor, so it needs Tesseract. CI installs `tesseract-ocr` in the `backend` and `evaluation` jobs.

## Consequences

- Scanned PDFs and photos become searchable and answerable with per-page method and confidence, and a warning when recognition is poor.
- Tables from text-layer PDFs and scans become pipe tables that the chunker keeps whole, improving lookups that need the header ("which policy has the 640 euro premium?").
- One new local install: Tesseract (see `docs/setup.md`). The .NET side ships PDFium and SkiaSharp with the NuGet packages.
- OCR is slow compared with text extraction (about 0.1–0.5 s per clean page on CPU here); it runs only on pages without a text layer, once, at ingestion.
- Reading order on table pages follows line positions, not the PDF's own order; this is deliberate so table rows stay together.
- Multi-page tables, handwritten notes and non-English documents without the matching Tesseract language data are not handled.
