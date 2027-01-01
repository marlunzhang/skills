# XSD Validation Guide

## Running Validation

```bash
# Validate word/document.xml against the WML subset schema
dotnet run --project scripts/dotnet/MiniMaxAIDocx.Cli -- validate --input input.docx --xsd assets/xsd/wml-subset.xsd

# Validate all XML parts against strict ISO 29500 via OpenXML SDK (default: 2019)
dotnet run --project scripts/dotnet/MiniMaxAIDocx.Cli -- validate --input input.docx --openxml --schema-version 2019

# Run programmatic business rule checks (margins, font sizes, heading skips, widths, rels, comments)
dotnet run --project scripts/dotnet/MiniMaxAIDocx.Cli -- validate --input input.docx --business

# Run template gate-check (REQUIRED for Scenario C; expects a template DOCX, not an XSD)
dotnet run --project scripts/dotnet/MiniMaxAIDocx.Cli -- validate --input output.docx --gate-check template.docx

# Combine all checks in one call (--xsd accepts a single schema path; --schema-version supports 2007|2010|2013|2016|2019|2021|365)
dotnet run --project scripts/dotnet/MiniMaxAIDocx.Cli -- validate --input output.docx --xsd assets/xsd/wml-subset.xsd --openxml --business --gate-check template.docx
```

---

## What wml-subset.xsd Covers

`XsdValidator` currently validates **`word/document.xml` only** (not `styles.xml`, `numbering.xml`, headers/footers, or comments; use OpenXML SDK's `OpenXmlValidator` for full multi-part ISO 29500 validation).

| Area | Elements Validated (in `word/document.xml`) |
|------|---------------------------------------------|
| Document structure | `w:document`, `w:body`, `w:sectPr` |
| Paragraphs | `w:p`, `w:pPr`, `w:r`, `w:rPr`, `w:t`, `w:fldChar`, `w:instrText`, `w:fldSimple` |
| Tables | `w:tbl`, `w:tblPr`, `w:tblGrid`, `w:tr`, `w:trPr`, `w:tc`, `w:tcPr` |
| Links & references | `w:hyperlink`, `w:bookmarkStart`, `w:bookmarkEnd`, `w:commentRangeStart`, `w:commentRangeEnd`, footnote/endnote refs |
| Track Changes | `w:ins`, `w:del` |
| Content controls | `w:sdt` |

Note: `CT_PPr`, `CT_RPr`, `CT_TblPr`, `CT_TrPr`, `CT_TcPr` use `xs:all` in `wml-subset.xsd`, so element *ordering* errors inside property bags are caught by `OpenXmlValidator` rather than this subset schema.

### What It Does NOT Cover

- Separate XML parts (`word/styles.xml`, `word/numbering.xml`, `word/header*.xml`, `word/footer*.xml`, `word/comments.xml`)
- DrawingML internals (`a:`, `pic:`, `wp:` — skipped via `processContents="skip"`)
- VML elements (`v:`, `o:`) — legacy shapes (skipped via `processContents="skip"`)
- Math elements (`m:`) — equations (skipped via `processContents="skip"`)
- Extended namespace internals (`w14`, `w15`, `w16*`) — extension attributes and block-level `##other` elements are skipped, but `CT_RPr`/`CT_PPr` (`xs:all`) do not allow `xs:any` children
- Custom XML data parts
- Relationship and content type validation (use `--business` for relationship checks)

---

## Interpreting Errors

> **Scope note:** `wml-subset.xsd` (`--xsd`) validates `word/document.xml` structure with `xs:all` property bags and relaxed attribute types (`xs:string`). Strict child-element ordering inside `pPr`/`rPr`/`tblPr`/`trPr`/`tcPr`, required `tblPr`/`tblGrid`, and enum value checks (e.g., `w:jc/@w:val`) are enforced by `--openxml` (`OpenXmlValidator`).

### Element Ordering Error (caught by `--openxml`)

```
ERROR: The element has unexpected child element 'http://schemas.openxmlformats.org/wordprocessingml/2006/main:jc'.
Location: /word/document.xml (/w:document[1]/w:body[1]/w:p[5]/w:pPr[1])
```

**Cause**: Child elements are in wrong ISO 29500 sequence. See `references/openxml_element_order.md`.
**Fix**: Run `$CLI fix-order --input doc.docx` or reorder children to match schema sequence.

### Missing Required Element (caught by `--openxml`)

```
ERROR: The element has incomplete content. List of possible elements expected: <w:tblPr>.
Location: /word/document.xml (/w:document[1]/w:body[1]/w:tbl[1])
```

**Cause**: A required child element is absent.
**Fix**: Add the missing element. Tables require both `w:tblPr` and `w:tblGrid` in strict OOXML.

### Invalid Attribute Value (caught by `--openxml`)

```
ERROR: The attribute 'http://schemas.openxmlformats.org/wordprocessingml/2006/main:val' has invalid value 'middle'.
Location: /word/document.xml (/w:document[1]/w:body[1]/w:p[12]/w:pPr[1]/w:jc[1])
```

**Cause**: An attribute value is not in the allowed ISO 29500 enumeration (`left`, `center`, `right`, `both`, `distribute`, etc.).
**Fix**: Use one of the valid enumeration values.

### Unexpected Element (caught by `--xsd` and `--openxml`)

```
ERROR: The element 'p' in namespace '.../wordprocessingml/2006/main' has invalid child element 'customTag'.
Location: /word/document.xml, line 200
```

**Cause**: An element not defined in the schema. May be a vendor extension or typo.
**Fix**: Check if it's a known extension (`w14`/`w15`/`w16`) under the appropriate `--schema-version`. If unknown, investigate or remove.

---

## Business Rules (`--business` vs `business-rules.xsd`)

`assets/xsd/business-rules.xsd` only defines reusable constraint **types** (`ST_MarginMeasure` 360–4320 DXA, `ST_BodyFontSize` 16–144 half-pt, `ST_PageWidth`/`ST_PageHeight` 5040–31680 DXA, etc.) with **no top-level root element** — passing it directly to `--xsd` fails with `document element is not declared`.

The CLI runs business rules programmatically via `--business` (`BusinessRuleValidator`):

| Rule | What It Checks |
|------|---------------|
| Margin bounds | 360–4320 DXA (error below 360, warning above 4320) |
| Font size bounds | Run `w:sz` 8–72pt for body, 10–96pt for headings (warnings) |
| Heading hierarchy | Warns on skipped levels (e.g., Heading1 → Heading3) |
| Table column widths | Sums `tcW` cells (`type="dxa"` or omitted) vs content width |
| Relationships | Errors on dangling `r:id`/`r:embed`/`r:link`; warns on orphaned non-implicit rels |
| Comments | Warns when comment parts are incomplete (4 core files; `people.xml` is optional) |

### Extending Business Rules

To add project-specific XSD 1.0 value constraints (supported by .NET's `XmlSchemaSet`), wrap `<xs:restriction>` inside an `<xs:simpleType>` (do not set `type="..."` on `<xs:attribute>` at the same time):

```xml
<!-- Require minimum 1-inch top margin -->
<xs:element name="pgMar">
  <xs:complexType>
    <xs:attribute name="top" use="required">
      <xs:simpleType>
        <xs:restriction base="xs:integer">
          <xs:minInclusive value="1440" />
        </xs:restriction>
      </xs:simpleType>
    </xs:attribute>
  </xs:complexType>
</xs:element>
```

For cross-element or cross-part rules (which XSD 1.0 cannot express), add checks programmatically in `BusinessRuleValidator.cs` or `GateCheckValidator.cs`.

---

## Gate-Check: Scenario C Hard Gate

In Scenario C (Apply Template), the output document **MUST** pass `--gate-check <template.docx>` before delivery:

```
1. Apply template  →  output.docx
2. Gate-check      →  dotnet run --project scripts/dotnet/MiniMaxAIDocx.Cli -- validate --input output.docx --gate-check template.docx
3. PASS?           →  Deliver to user
4. FAIL?           →  Fix issues, re-validate, repeat until PASS
```

**This is a hard gate.** A document that fails gate-check validation is NOT deliverable, even if it opens correctly in Word.

---

## Handling Extension Elements & Validation Errors

### Vendor Extensions & Markup Compatibility

`assets/xsd/wml-subset.xsd` declares `anyAttribute namespace="##other" processContents="skip"` on `CT_Document`, `CT_P`, `CT_R`, `CT_Row`, and `CT_SectPr` (so `mc:Ignorable`, `w14:paraId`, `w14:textId`, etc. pass), and `<xs:any namespace="##other" processContents="skip"/>` in `CT_Body`, `CT_P`, `CT_R`, `CT_Cell`, `CT_Hyperlink`, `CT_RunTrackChange`, and before `w:sectPrChange` in `CT_SectPr` (so `mc:AlternateContent`, `m:oMath*`, and `w15:footnoteColumns` pass).

However, `CT_RPr` and `CT_ParaRPr` use `xs:all`, which cannot contain `xs:any` in XSD 1.0. Any undeclared element or attribute in `w:` — or an extension child such as `w14:shadow`/`w14:glow` inside `w:rPr` — causes `XsdValidator` to emit **`XmlSeverityType.Error` (exit code 1), NOT a warning**:

```
ERROR: The element 'rPr' in namespace '.../wordprocessingml/2006/main' has invalid child element 'shadow' in namespace 'http://schemas.microsoft.com/office/word/2010/wordml'.
```

### Recommended Approach

1. Run `--xsd` together with `--openxml --schema-version 2019` (or `365` for newer Microsoft extensions).
2. If `--xsd` reports an `Error` on a known `w14`/`w15`/`w16*` child element inside `w:rPr`/`w:pPr`, cross-check against `--openxml --schema-version 365`: if `--openxml` passes with 0 errors, it is a real Word extension outside the subset schema.
3. All `--xsd` errors on standard `w:` elements or attributes (and all `--openxml` errors) are must-fix.
4. Review warnings from `--business` and fix any unexpected structural or relationship issues.
