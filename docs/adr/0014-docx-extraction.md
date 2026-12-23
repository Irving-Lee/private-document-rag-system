# ADR-0014: Word (.docx) extraction

- Status: Accepted (Phase 9)
- Relates to: [ADR-0008](0008-structure-aware-chunking-and-embeddings.md) (structure-aware chunking), [ADR-0013](0013-ocr-and-table-extraction.md) (OCR and table extraction), [ADR-0012](0012-rag-evaluation-harness.md) (evaluation harness)

## Context

M3 "Real-world docs" lists "OCR, tables, metadata, filters, DOCX and images". ADR-0013 covered scanned PDFs, images and tables; Word files are the remaining format. Word documents carry real structure (heading styles, lists, tables) that plain-text extraction would throw away, and the chunker's context headers ("Warranty Terms › Claims") work best when that structure is kept.

As with everything else, extraction must be local and free, run on Windows, macOS and Linux, and add no external program to install.

## Decisions

### D1 – DocumentFormat.OpenXml 3.5.1

Microsoft's official Open XML SDK (MIT, `DocumentFormat.OpenXml` 3.5.1, managed code, no native binaries) reads the `word/document.xml` part of a `.docx` package. Alternatives: Mammoth converts to HTML and would need an HTML-to-Markdown step; LibreOffice headless or pandoc are external programs that break the "nothing extra to install" rule of ADR-0013. The SDK gives direct access to styles, tables and content controls, which the structure mapping needs.

### D2 – Word structure becomes the Markdown the chunker already reads

`DocxTextExtractor` (Infrastructure) walks the document body in order and writes text that `StructureParser` already understands:

- Paragraphs with the built-in styles `Heading1`..`Heading6` become `#`..`######` headings; `Title` becomes level 1. Paragraphs without those styles but with an outline level (0–5) are headings too. The parser then assigns section paths as for Markdown.
- Numbered paragraphs (`w:numPr`) become `1.` items and `ListParagraph` style paragraphs become `-` items.
- Tables (`w:tbl`) become pipe tables, header row first, rows padded to the widest row; `|` inside a cell becomes `/` and line breaks inside a cell become spaces. The chunker keeps tables whole, as for ADR-0013.
- Content controls (`w:sdt`) are read through; tracked deletions (`w:del`), images, comments, footnotes and text boxes are skipped. Tabs and line breaks become spaces and newlines.

### D3 – One page per Word file

Word has no fixed pages: pagination depends on the viewer, the printer and the fonts. A `.docx` is therefore one page with `ExtractionMethod.Text` and no OCR confidence. Explicit page breaks are not treated as page boundaries.

### D4 – Broken and password-protected files fail with clear messages

Encrypted Office files and old binary `.doc` files are both stored as OLE compound files (`D0 CF 11 E0` signature). Encrypted files contain an `EncryptionInfo` stream in their directory, which is detected before reading; they fail with the usual "password-protected" message. Other compound files (old `.doc`, renamed files) fail with "old Word (.doc) documents are not supported; save the file as .docx". A file that cannot be opened as a package (truncated, not a zip) raises `CorruptDocumentException`, which fails the document with "it is damaged or not a real Word document (.docx)". All of these keep the file so it can be replaced and reindexed.

### D5 – Evaluation covers Word files

`samples/eval/make_docx.py` writes the package by hand (standard library `zipfile`, fixed timestamps, no metadata), so the output is reproducible without Word or third-party writers. It generates `warranty-terms.docx`: a heading, a parts table and a claims clause, all fictional. The golden set grows to 14 documents and 89 items with the category `docx`: a table lookup, a date, an amount and an unanswerable question about a part that is not covered. The `.docx` is covered by unit tests (headings, outline levels, tables, lists, content controls, deletions, corrupt and encrypted files) and an integration test through the real API.

## Consequences

- Word files become searchable with their headings, lists and tables intact, and context headers look the same as for Markdown documents.
- No new install for the user; the library is managed and cross-platform.
- Older binary `.doc` files (Word 97–2003) are not supported and fail with a clear message. Users save as `.docx`.
- Images, footnotes, text boxes and comments in Word files are ignored; only body text is indexed.
- A Word file is one page, so citations always point to page 1 of the file.
