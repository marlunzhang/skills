#!/usr/bin/env bash
set -euo pipefail

usage() {
  echo "Usage: $(basename "$0") <file.doc> [output_directory]"
  echo "Convert .doc to .docx using LibreOffice."
  exit 1
}

if [ $# -lt 1 ]; then
  usage
fi

INPUT="$1"
OUTDIR="${2:-.}"

if [ ! -f "$INPUT" ]; then
  echo "Error: File not found: $INPUT" >&2
  exit 1
fi

SOFFICE_BIN=""
if command -v soffice &>/dev/null; then
  SOFFICE_BIN="$(command -v soffice)"
elif command -v libreoffice &>/dev/null; then
  SOFFICE_BIN="$(command -v libreoffice)"
else
  for p in \
    "/Applications/LibreOffice.app/Contents/MacOS/soffice" \
    "/usr/bin/soffice" \
    "/usr/local/bin/soffice" \
    "/usr/lib/libreoffice/program/soffice" \
    "/snap/bin/libreoffice" \
    "/opt/libreoffice/program/soffice"; do
    if [ -x "$p" ]; then
      SOFFICE_BIN="$p"
      break
    fi
  done
fi

if [ -z "$SOFFICE_BIN" ]; then
  echo "Error: soffice/libreoffice is required for .doc conversion but not found." >&2
  case "$(uname -s)" in
    Darwin) echo "Install LibreOffice: brew install --cask libreoffice" >&2 ;;
    Linux)  echo "Install LibreOffice: sudo apt-get install -y libreoffice-writer  # or dnf/pacman" >&2 ;;
    *)      echo "Install LibreOffice: https://www.libreoffice.org/download/" >&2 ;;
  esac
  exit 1
fi

FILENAME="$(basename "$INPUT")"
BASENAME="${FILENAME%.[Dd][Oo][Cc]}"
mkdir -p "$OUTDIR"

PROFILE_DIR=$(mktemp -d "${TMPDIR:-/tmp}/lo-profile.XXXXXX")
trap 'rm -rf "$PROFILE_DIR"' EXIT
if command -v python3 &>/dev/null; then
    PROFILE_URL="file://$(python3 - "$PROFILE_DIR" <<'PY'
import sys, urllib.parse
print(urllib.parse.quote(sys.argv[1]))
PY
)"
else
    PROFILE_URL="file://$PROFILE_DIR"
fi

echo "Converting: $INPUT -> $OUTDIR/$BASENAME.docx"
if ! CONV_LOG=$("$SOFFICE_BIN" "-env:UserInstallation=$PROFILE_URL" --headless --convert-to docx --outdir "$OUTDIR" "$INPUT" 2>&1); then
  echo "Error: LibreOffice conversion command failed:" >&2
  echo "$CONV_LOG" >&2
  exit 1
fi

OUTPUT="$OUTDIR/$BASENAME.docx"
if [ ! -f "$OUTPUT" ]; then
  echo "Error: Conversion failed. Output file not created: $OUTPUT (if a LibreOffice desktop instance is running, close it or retry)" >&2
  [ -n "$CONV_LOG" ] && echo "$CONV_LOG" >&2
  exit 1
fi

echo "Success: $OUTPUT"
