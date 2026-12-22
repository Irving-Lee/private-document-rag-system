#!/usr/bin/env python3
"""Generates the OCR and table samples (ADR-0013): an image-only PDF (scan), a text-layer PDF
with a table and an image with a table. All data is fictional. Run from the repository root:
    python3 samples/eval/make_scanned.py
Requires reportlab and Pillow (DejaVu Sans font). The output is deterministic (no timestamps).
"""
import io
import os

from PIL import Image, ImageDraw, ImageFont
from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.lib.units import mm
from reportlab.lib.utils import ImageReader
from reportlab.pdfgen import canvas
from reportlab.platypus import Paragraph, SimpleDocTemplate, Spacer, Table, TableStyle

HERE = os.path.dirname(os.path.abspath(__file__))
DOCS = os.path.join(HERE, "docs")
DPI = 200
FONT = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
FONT_BOLD = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"

RENT_NOTICE = [
    ("bold", "Notice of Rent Increase"),
    ("small", "Synthetic sample document for evaluation. Not a real notice."),
    ("text", "From Example Rentals BV, dated 2 May 2025, to Jane Example, Teststraat 14 B."),
    ("text", "From 1 July 2025 the monthly rent for Teststraat 14 B increases to 1,538 euro."),
    ("text", "The deposit stays at 2,900 euro. No extra deposit is needed."),
    ("text", "A late payment fee of 25 euro applies when the rent is more than 14 days late."),
    ("text", "Questions about this notice? Write to rentals@example.test."),
]

FLEET_TABLE = [
    ["Vehicle", "Plate", "Annual premium"],
    ["Van 1", "X-101-TS", "820 euro"],
    ["Van 2", "X-102-TS", "845 euro"],
    ["Car 3", "X-103-TS", "610 euro"],
]

FLEET = [
    ("bold", "Fleet Insurance Schedule"),
    ("small", "Synthetic sample document for evaluation. Not a real schedule."),
    ("table", FLEET_TABLE),
    ("text", "All vehicles are insured with Example Fleet Insurance until 31 December 2025."),
]


def draw_page(lines, columns=(90, 950, 1450), top=120, line_step=52):
    """Draws text lines on an A4 page at DPI; a table is given as ("table", rows)."""
    size = (int(210 / 25.4 * DPI), int(297 / 25.4 * DPI))
    image = Image.new("RGB", size, "white")
    draw = ImageDraw.Draw(image)
    body = ImageFont.truetype(FONT, 30)
    small = ImageFont.truetype(FONT, 22)
    bold = ImageFont.truetype(FONT_BOLD, 38)
    y = top

    def draw_wrapped(text, font, x):
        nonlocal y
        words, line = text.split(), ""
        for word in words:
            candidate = f"{line} {word}".strip()
            if draw.textlength(candidate, font=font) > size[0] - x - 90 and line:
                draw.text((x, y), line, fill="black", font=font)
                y += line_step
                line = word
            else:
                line = candidate
        draw.text((x, y), line, fill="black", font=font)
        y += int(line_step * 1.6)

    for kind, value in lines:
        if kind == "bold":
            draw.text((90, y), value, fill="black", font=bold)
            y += int(line_step * 1.4)
        elif kind == "small":
            draw.text((90, y), value, fill="black", font=small)
            y += line_step
        elif kind == "table":
            for row in value:
                for x, cell in zip(columns, row):
                    draw.text((x, y), cell, fill="black", font=body)
                y += line_step
            y += int(line_step * 0.8)
        else:
            draw_wrapped(value, body, 90)

    return image


def image_pdf(path, image):
    """A one-page PDF that only contains a full-page image (no text layer), like a scan."""
    pdf = canvas.Canvas(path, pagesize=A4, invariant=1)
    pdf.setTitle(os.path.basename(path))
    pdf.setAuthor("Private Document RAG System")
    width, height = A4
    pdf.drawImage(ImageReader(io.BytesIO(png_bytes(image))), 0, 0, width=width, height=height)
    pdf.showPage()
    pdf.save()
    print("wrote", path, os.path.getsize(path), "bytes")


def png_bytes(image):
    buffer = io.BytesIO()
    image.save(buffer, format="PNG", optimize=False)
    return buffer.getvalue()


def premium_table(path):
    doc = SimpleDocTemplate(path, pagesize=A4, leftMargin=20 * mm, rightMargin=20 * mm, topMargin=20 * mm,
                            bottomMargin=20 * mm, title=os.path.basename(path), author="Private Document RAG System", invariant=1)
    styles = getSampleStyleSheet()
    story = [
        Paragraph("Additional Home Insurance Premiums", styles["Heading1"]),
        Paragraph("Synthetic sample document for evaluation. Not a real policy.", styles["BodyText"]),
        Spacer(1, 8),
        Table([
            ["Policy", "Cover", "Excess", "Premium"],
            ["Home contents", "Contents up to 75,000 euro", "250 euro", "14.50 euro"],
            ["Bicycle theft", "Theft outside the home", "100 euro", "6.80 euro"],
            ["Travel baggage", "Baggage up to 3,000 euro", "75 euro", "4.25 euro"],
        ], colWidths=[95, 175, 70, 70], hAlign="LEFT", style=TableStyle([
            ("GRID", (0, 0), (-1, -1), 0.5, colors.black),
            ("BACKGROUND", (0, 0), (-1, 0), colors.lightgrey),
            ("FONTNAME", (0, 0), (-1, 0), "Helvetica-Bold"),
            ("FONTSIZE", (0, 0), (-1, -1), 10),
            ("LEFTPADDING", (0, 0), (-1, -1), 6),
        ])),
        Spacer(1, 10),
        Paragraph("Table 1: extra covers. Premiums are per month in euro and are collected monthly by direct debit.", styles["BodyText"]),
        Spacer(1, 8),
        Paragraph("The excess is deducted from every claim under the cover. Contact Example Insurance for changes.", styles["BodyText"]),
    ]
    doc.build(story)
    print("wrote", path, os.path.getsize(path), "bytes")


image_pdf(os.path.join(DOCS, "scanned-rent-notice.pdf"), draw_page(RENT_NOTICE))
premium_table(os.path.join(DOCS, "premium-table.pdf"))
fleet_path = os.path.join(DOCS, "fleet-table.png")
draw_page(FLEET, columns=(90, 880, 1300)).save(fleet_path)
print("wrote", fleet_path, os.path.getsize(fleet_path), "bytes")
