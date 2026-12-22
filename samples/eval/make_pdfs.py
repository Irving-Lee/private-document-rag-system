#!/usr/bin/env python3
"""Generates the two synthetic PDF samples (renewal letter, tax assessment).

All data is fictional. Run from the repository root:
    python3 samples/eval/make_pdfs.py
Requires reportlab. The output is deterministic (no timestamps).
"""
import os
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.lib.units import mm
from reportlab.platypus import Paragraph, SimpleDocTemplate, Spacer

HERE = os.path.dirname(os.path.abspath(__file__))
DOCS = os.path.join(HERE, "docs")

RENEWAL = [
    ("h1", "Renewal Letter"),
    ("p", "Synthetic sample document for evaluation. Not a real letter."),
    ("p", "From Example Rentals BV, Teststraat 12, 1234 AB Teststad, to Jane Example, Teststraat 14 B, 1234 AB Teststad."),
    ("p", "Teststad, 10 January 2025."),
    ("h2", "Renewal"),
    ("p", "The lease for Teststraat 14 B is renewed for 12 months, from 1 March 2025 to 28 February 2026."),
    ("h2", "Rent"),
    ("p", "Starting 1 April 2025 the monthly rent increases from 1,450 euro to 1,510 euro, following the yearly indexation."),
    ("h2", "Deposit and conditions"),
    ("p", "The deposit stays at 2,900 euro and no extra deposit is needed. All other conditions of the original lease agreement stay the same."),
    ("p", "Please sign and return one copy within 14 days."),
]

TAX = [
    ("h1", "Income Tax Assessment 2023"),
    ("p", "Synthetic sample document for evaluation. Not a real assessment."),
    ("p", "From Example Tax Office, dated 15 April 2024, to Jane Example, Teststraat 14 B, 1234 AB Teststad."),
    ("p", "Assessment number: TA-2023-778812."),
    ("h2", "Income"),
    ("p", "Taxable income (box 1): 48,200 euro."),
    ("h2", "Calculation"),
    ("p", "Income tax due: 9,870 euro. You paid 9,100 euro in advance, so 770 euro must be paid."),
    ("p", "Mortgage interest deduction applied: 2,150 euro."),
    ("h2", "Payment"),
    ("p", "Pay 770 euro before 31 May 2024 to account NL00 XXXX 0000 0000 01, mentioning the assessment number."),
    ("h2", "Objection"),
    ("p", "If you disagree with this assessment, you can object in writing within 6 weeks."),
]


def build(name, lines):
    path = os.path.join(DOCS, name)
    doc = SimpleDocTemplate(path, pagesize=A4, leftMargin=20 * mm, rightMargin=20 * mm,
                            topMargin=20 * mm, bottomMargin=20 * mm, title=name, author="Private Document RAG System",
                            invariant=1)
    styles = getSampleStyleSheet()
    story = []
    for kind, text in lines:
        story.append(Paragraph(text, styles[{"h1": "Heading1", "h2": "Heading2", "p": "BodyText"}[kind]]))
        story.append(Spacer(1, 6))
    doc.build(story)
    print("wrote", path, os.path.getsize(path), "bytes")


build("renewal-letter-2025.pdf", RENEWAL)
build("tax-assessment-2023.pdf", TAX)
