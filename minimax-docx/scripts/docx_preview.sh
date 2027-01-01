#!/usr/bin/env bash
set -euo pipefail

usage() {
  echo "Usage: $(basename "$0") <file.docx>"
  echo "Preview DOCX content as plain text."
  exit 1
}

if [ $# -lt 1 ]; then
  usage
fi

INPUT="$1"

if [ ! -f "$INPUT" ]; then
  echo "Error: File not found: $INPUT" >&2
  exit 1
fi

FILE_SIZE=$(du -h "$INPUT" | cut -f1)
echo "=== DOCX Preview: $(basename "$INPUT") ==="
echo "File size: $FILE_SIZE"

if command -v pandoc &>/dev/null; then
  PANDOC_ERR=$(mktemp "${TMPDIR:-/tmp}/docx-preview-err.XXXXXX")
  trap 'rm -f "$PANDOC_ERR"' EXIT
  if ! CONTENT=$(pandoc -f docx -t plain "$INPUT" 2>"$PANDOC_ERR"); then
    echo "Error: pandoc failed to extract text from $INPUT:" >&2
    cat "$PANDOC_ERR" >&2
    exit 1
  fi
  WORD_COUNT=$(printf '%s\n' "$CONTENT" | wc -w | tr -d ' ')
  EST_PAGES=$(( (WORD_COUNT + 249) / 250 ))
  echo "Word count: $WORD_COUNT"
  echo "Estimated pages: $EST_PAGES"
  echo "---"
  printf '%s\n' "$CONTENT"
else
  echo "(pandoc not available, falling back to XML text extract)"
  echo "---"
  if command -v python3 &>/dev/null; then
    python3 - "$INPUT" <<'PYEOF'
import sys, zipfile, xml.etree.ElementTree as ET
W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
try:
    with zipfile.ZipFile(sys.argv[1]) as zf:
        root = ET.fromstring(zf.read("word/document.xml"))
except Exception as exc:
    print(f"Error: cannot read word/document.xml from {sys.argv[1]}: {exc}", file=sys.stderr)
    sys.exit(1)
lines = []
for p in root.iter(f"{W}p"):
    txt = "".join(t.text or "" for t in p.iter(f"{W}t")).strip()
    if txt:
        lines.append(txt)
for line in lines[:200]:
    print(line)
if len(lines) > 200:
    print(f"... ({len(lines) - 200} more paragraphs truncated)")
PYEOF
  elif command -v unzip &>/dev/null; then
    RAW_XML=$(unzip -p "$INPUT" word/document.xml 2>/dev/null || true)
    if [ -z "$RAW_XML" ]; then
      echo "Error: Could not extract word/document.xml from $INPUT" >&2
      exit 1
    fi
    # Strip tags and cap output using POSIX awk (avoids GNU-only sed \n and SIGPIPE)
    printf '%s\n' "$RAW_XML" | awk '{gsub(/<\/w:p>/, "\n"); gsub(/<[^>]*>/, ""); print}' | awk 'NF && c < 100 {print; c++}'
  else
    echo "Error: Neither pandoc, python3, nor unzip is available to preview $INPUT" >&2
    exit 1
  fi
fi
