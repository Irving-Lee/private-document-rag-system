# Phase 9: Real-world documents (OCR, tables and Word files)

Phase 9 makes Vault read the documents people actually have: scanned PDFs, photos of notices, PDFs with tables and Word files. Scanned pages and images are read with the local Tesseract tool, every OCR page stores its confidence, poorly recognised documents get a visible warning, and tables from text-layer PDFs and scans become Markdown tables that stay in one chunk ([ADR-0013](adr/0013-ocr-and-table-extraction.md)). Word files (`.docx`) keep their headings, lists and tables ([ADR-0014](adr/0014-docx-extraction.md)). This page explains what changed, how to use it and what it measured.

## What is in the repository

| Path | Content |
|---|---|
| `backend/src/PrivateRag.Application/Configuration/OcrOptions.cs` | `Ocr` settings and validation |
| `backend/src/PrivateRag.Application/Abstractions/IOcrEngine.cs`, `IPdfPageRenderer.cs`, `ITextExtractor.cs` | OCR engine, page renderer and extraction contracts (`OcrWord` with boxes and confidence, `CorruptDocumentException`) |
| `backend/src/PrivateRag.Application/Ocr/TableDetector.cs` | layout-based table detection, Markdown output, reading-order text |
| `backend/src/PrivateRag.Application/Ocr/OcrWarning.cs` | low-confidence warning text |
| `backend/src/PrivateRag.Infrastructure/Ocr/` | `TesseractOcrEngine`, `TesseractTsvParser`, `ProcessRunner` (timeout, no shell) |
| `backend/src/PrivateRag.Infrastructure/TextExtraction/` | hybrid `DocumentTextExtractor`, `DocxTextExtractor` (DocumentFormat.OpenXml 3.5.1), `PdfiumPageRenderer` (PDFtoImage 6.1.0), temp-image helper |
| `backend/src/PrivateRag.Infrastructure/SystemStatus/OcrStatusService.cs` | `/api/system/ocr-status` |
| `backend/src/PrivateRag.Infrastructure/Migrations/*_AddDocumentWarning.cs` | `documents.warning` |
| `samples/eval/make_scanned.py` | deterministic generator for the scanned notice PDF, the premium table PDF and the fleet table image |
| `samples/eval/make_docx.py` | deterministic generator (hand-built package) for the Word warranty file |
| `samples/eval/golden.json` | 14 documents, 89 items (new categories `ocr`, `table` and `docx`) |
| tests | Application 319, Infrastructure 83 (11 Word, 1 opt-in live OCR), API 31, Integration 44 (7 OCR/table, 2 Word) |

## Using it

1. Install Tesseract once ([setup, section 4a](setup.md#4a-ocr-for-scanned-pdfs-and-images)) and restart the backend. Word files need nothing extra.
2. `curl -s localhost:5000/api/system/ocr-status` should show `"available":true`.
3. Upload a scanned PDF or an image (`.png`, `.jpg`, `.jpeg`). The list shows the status; "View text" shows `Page 1 · ocr · 96 % confidence` per page.
4. A document with a poorly recognised page stays `Ready` with an amber warning: "Some pages were read with OCR at low confidence (lowest NN %). Check the original..."
5. Text-layer PDFs with tables and Word files with tables show the table as `| Policy | Excess | Premium |` rows in the text preview and chunks; Word headings become section paths ("Warranty Terms › Claims").
6. An old `.doc` file, or a `.docx` that is damaged or renamed, ends as `Failed` with a message that says what to do.

## How it works (in one paragraph)

Each PDF page keeps its text layer when it has at least 20 characters; otherwise it is rendered at 200 dpi with PDFium and read by `tesseract IMAGE - -l eng --psm 6 tsv`, whose word boxes and confidences are parsed. Image uploads are one OCR page. A `.docx` is read as one page: `Heading 1`–`6` (or an outline level) become `#` headings, lists become `-`/`1.` items and Word tables become pipe tables. The same `TableDetector` runs on PdfPig word boxes (text layer) and Tesseract boxes (OCR): words form lines, lines split into cells at wide gaps, and runs of at least three column-aligned lines become Markdown tables. `StructureParser` already recognises pipe lines as tables and `TextChunker` keeps them whole, so nothing downstream had to change.

## Validation

All checks from the standing gate: `validate.sh` (Release build with warnings as errors, 477 backend tests, no pending model changes, frontend lint and build), the golden-set check (`--validate-only`) and the evaluation runs below.

| Check | Result |
|---|---|
| Spike: PDFtoImage 6.1.0 on 6-CPU ARM, A4 at 200 dpi | renders in 1.6 s including process start (2481×3508 px) |
| OCR confidence, synthetic scans (Tesseract 5.3.4) | 95.8 % (rent notice PDF), 95.3 % (fleet table image) |
| Retrieval-only run, 89 items | Recall@1 0.882, Recall@3 0.987, Recall@8 1.000, MRR 0.935; all 4 OCR items, the OCR follow-up, all 6 table items and all 3 answerable Word items at rank 1; search p50 385 ms |
| Full run (answers and LLM judge), 85 items | Recall@1 0.920, MRR 0.957; answer accuracy 0.889, faithfulness 0.917; all 10 OCR and table answers, the OCR follow-up answer and the unanswerable fleet refusal correct; refusal 1.000, rewrite 1.000 |
| Word category full run (answers and judge), 4 items | 3 of 3 answered correctly and faithfully; the unanswerable question correctly refused; refusal accuracy 1.000 |

New retrieval baseline (`samples/eval/baseline-retrieval.json`): Recall@1 0.882, Recall@3 0.987, Recall@8 1.000, MRR 0.935 (Phase 8 baseline on 73 items: 0.905 / 0.984 / 1.000 / 0.946). Recall@1 is a little lower because the corpus is now harder in a realistic way: the scanned rent notice and the premium table overlap with the lease and home insurance documents (for example, both mention a 2,900 euro deposit or a 250 euro excess), so some lease and insurance questions now rank a second document first. Recall@8 stays at 1.000. Approximate-nearest-neighbour search is not deterministic: the 85-item runs before Word files gave 0.863 and 0.877, and the 89-item run with Word files 0.882.

Full run (`samples/eval/baseline.json` at the time, now archived as `samples/eval/baseline-phase9.json`, 85 items, before Word files): Recall@1 0.920, Recall@3 0.987, Recall@8 1.000, MRR 0.957; refusal accuracy 1.000, facts accuracy 0.946, answer accuracy 0.889 (56 of 63), faithfulness 0.917, rewrite accuracy 1.000; search p50 220 ms. Full mode rewrites each query before searching, so its Recall@1 is higher than the retrieval-only run. All four rent-notice questions, the OCR follow-up question, the six premium and fleet-table questions and the unanswerable fleet question passed. The full baseline will be regenerated in the later accuracy phase described below, so that it also covers the Word file.

Word category run (4 items, `--category docx`): "The pump of the espresso machine is covered by the warranty for 3 years", "Claims must be reported to Kade Appliance within 21 days of the defect", "240 euro" for the boiler payout, and "I could not find an answer to this question in your documents" for the milk frother. All judged correct, with facts checked and faithful.

## Follow-up: answer accuracy

Answer accuracy on the full run is 0.889, 0.045 below the Phase 8 baseline (0.934). The misses are ordinary answer-quality slips of the 7B chat model that the judge flags (for example answers that do not match the reference facts, or that add extra figures the question did not ask for), spread over old and new documents; none is a retrieval or extraction failure. The new baseline records this. Raising answer accuracy is planned as a later phase (answer-prompt tuning, optional larger model). Answer latency in this sandbox rose to p50 61 s (Phase 8: 5.7 s) with no code change on that path; search latency is unchanged, so it reflects sandbox CPU load rather than the OCR or Word work.

## Limitations

- Tables are detected per page; a table split over a page break becomes two tables. Word tables are taken as they are in the file.
- A table in a PDF needs at least a header and two rows; small label/value pairs are not tables.
- Handwriting, checkboxes and non-English documents without the matching Tesseract language data are not supported.
- OCR accuracy on real scans depends on scan quality; the per-page confidence and the warning make poor results visible, and a re-scan at 200–300 dpi usually fixes them.
- The default `--psm 6` suits single-column pages; very dense multi-column layouts may interleave columns in reading order.
- A Word file is one page, because pagination depends on the viewer; images, footnotes, text boxes, comments and tracked deletions are skipped, and old binary `.doc` files are rejected with a clear message.

## On your machine

One new install: Tesseract ([setup, section 4a](setup.md#4a-ocr-for-scanned-pdfs-and-images)). Word files need nothing extra. Then apply the new migration:

```bash
dotnet ef database update --project backend/src/PrivateRag.Infrastructure --startup-project backend/src/PrivateRag.Api
```

The evaluation commands from [phase-8.md](phase-8.md) still work; `--validate-only` and the runs now also need Tesseract for the scanned evaluation documents.
