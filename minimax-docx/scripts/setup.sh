#!/usr/bin/env bash
# minimax-docx Environment Setup & Initialization Script
# Supports: macOS (Homebrew), Linux (apt/dnf/pacman), WSL
# License: MIT
set -euo pipefail

# Force English output for dotnet CLI
export DOTNET_CLI_UI_LANGUAGE=en

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
DOTNET_DIR="$SCRIPT_DIR/dotnet"
# Keep setup logs out of the skill/workspace directory
LOG_FILE="${MINIMAX_DOCX_LOG:-${TMPDIR:-/tmp}/minimax-docx-setup.log}"

# --- Colors ---
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m'

log()   { echo -e "${GREEN}[OK]${NC}    $*"; }
warn()  { echo -e "${YELLOW}[WARN]${NC}  $*"; }
fail()  { echo -e "${RED}[FAIL]${NC}  $*"; }
info()  { echo -e "${BLUE}[INFO]${NC}  $*"; }
step()  { echo -e "\n${BLUE}=== $* ===${NC}"; }

# --- Detect OS & Package Manager ---
detect_platform() {
    OS="unknown"
    PKG_MGR="unknown"
    ARCH="$(uname -m)"

    case "$(uname -s)" in
        Darwin)
            OS="macos"
            if command -v brew &>/dev/null; then
                PKG_MGR="brew"
            else
                PKG_MGR="none"
            fi
            ;;
        Linux)
            OS="linux"
            if [ -f /etc/os-release ]; then
                . /etc/os-release
                case "$ID" in
                    ubuntu|debian|linuxmint|pop)
                        PKG_MGR="apt"
                        ;;
                    fedora|rhel|centos|rocky|alma)
                        PKG_MGR="dnf"
                        ;;
                    arch|manjaro|endeavouros)
                        PKG_MGR="pacman"
                        ;;
                    opensuse*|sles)
                        PKG_MGR="zypper"
                        ;;
                    alpine)
                        PKG_MGR="apk"
                        ;;
                    *)
                        PKG_MGR="unknown"
                        ;;
                esac
            fi
            # Detect WSL
            if grep -qi microsoft /proc/version 2>/dev/null; then
                OS="wsl"
            fi
            ;;
        MINGW*|MSYS*|CYGWIN*)
            OS="windows-git-bash"
            PKG_MGR="none"
            ;;
    esac

    echo "Platform: $OS ($ARCH), Package Manager: $PKG_MGR"
}

# --- Helper: append ~/.dotnet to shell rc files once ---
add_dotnet_to_bashrc() {
    local line='export PATH="$HOME/.dotnet:$PATH"'
    export PATH="$HOME/.dotnet:$PATH"
    for rc in "$HOME/.bashrc" "$HOME/.zshrc"; do
        # Only create ~/.zshrc when zsh is present/current; never clobber existing files
        if [ "$rc" = "$HOME/.zshrc" ] && [ ! -f "$rc" ] && [ "${SHELL:-}" != *zsh ] && ! command -v zsh &>/dev/null; then
            continue
        fi
        if [ -f "$rc" ] && grep -qF "$line" "$rc"; then
            continue
        fi
        echo "$line" >> "$rc"
    done
    return 0
}

# --- Helper: run apk with sudo only when not root ---
run_apk() {
    if [ "$(id -u)" -eq 0 ]; then
        apk "$@"
    else
        sudo apk "$@"
    fi
}

APT_UPDATED=false

# --- Helper: run apt-get update once per session ---
apt_update_once() {
    if $APT_UPDATED; then
        return 0
    fi
    if sudo apt-get update -qq; then
        APT_UPDATED=true
        return 0
    fi
    warn "apt-get update failed; package cache may be stale"
    return 1
}

# --- Helper: install .NET 10 via Microsoft dotnet-install.sh ---
install_dotnet_via_script() {
    local installer
    installer="$(mktemp "${TMPDIR:-/tmp}/dotnet-install.XXXXXX")"
    if command -v wget &>/dev/null; then
        if ! wget -q "https://dot.net/v1/dotnet-install.sh" -O "$installer"; then
            rm -f "$installer"
            fail "Failed to download dotnet-install.sh with wget"
            return 1
        fi
    elif command -v curl &>/dev/null; then
        if ! curl -fsSL "https://dot.net/v1/dotnet-install.sh" -o "$installer"; then
            rm -f "$installer"
            fail "Failed to download dotnet-install.sh with curl"
            return 1
        fi
    else
        rm -f "$installer"
        fail "Neither wget nor curl is available to download dotnet-install.sh"
        return 1
    fi
    if ! chmod +x "$installer"; then
        rm -f "$installer"
        fail "Failed to make dotnet-install.sh executable"
        return 1
    fi
    if ! "$installer" --channel 10.0 --install-dir "$HOME/.dotnet"; then
        rm -f "$installer"
        fail "dotnet-install.sh failed"
        return 1
    fi
    rm -f "$installer"
    add_dotnet_to_bashrc
}

# --- .NET SDK Installation ---
install_dotnet() {
    step "Checking .NET SDK"

    if command -v dotnet &>/dev/null; then
        local ver
        ver=$(dotnet --version 2>/dev/null || echo "0")
        local major="${ver%%.*}"
        if [ "$major" -ge 10 ] 2>/dev/null; then
            log "dotnet $ver already installed (>= 10.0 OK)"
            return 0
        else
            warn "dotnet $ver found but < 10.0, upgrading..."
        fi
    fi

    info "Installing .NET SDK..."
    case "$PKG_MGR" in
        brew)
            brew install --cask dotnet-sdk
            ;;
        apt)
            local pkg_status
            pkg_status="$(dpkg-query -W -f='${Status}' dotnet-sdk-10.0 2>/dev/null || true)"
            if [ "$pkg_status" != "install ok installed" ]; then
                info "Installing .NET 10 SDK via Microsoft install script..."
                apt_update_once || true
                sudo apt-get install -y -qq wget apt-transport-https
                install_dotnet_via_script
            else
                info "dotnet-sdk-10.0 package is installed; checking PATH..."
            fi
            ;;
        dnf)
            sudo dnf install -y dotnet-sdk-10.0
            ;;
        pacman)
            sudo pacman -S --noconfirm dotnet-sdk
            ;;
        zypper)
            sudo zypper install -y dotnet-sdk-10.0
            ;;
        apk)
            run_apk add --no-cache dotnet10-sdk
            ;;
        none)
            if [ "$OS" = "windows-git-bash" ]; then
                fail "On Windows, install .NET SDK from: https://dotnet.microsoft.com/download"
                fail "Then restart your terminal and re-run this script."
                return 1
            fi
            # Fallback: use Microsoft install script
            info "Using Microsoft install script..."
            install_dotnet_via_script
            ;;
        *)
            warn "Unknown package manager. Install .NET SDK manually: https://dotnet.microsoft.com/download"
            return 1
            ;;
    esac

    # Verify
    if command -v dotnet &>/dev/null; then
        local installed_ver installed_major
        installed_ver="$(dotnet --version 2>/dev/null || echo "0")"
        installed_major="${installed_ver%%.*}"
        if [ "$installed_major" -ge 10 ] 2>/dev/null; then
            log "dotnet $installed_ver installed (>= 10.0 OK)"
        else
            fail "dotnet $installed_ver is still < 10.0 after install. Install .NET 10 SDK manually: https://dotnet.microsoft.com/download"
            return 1
        fi
    else
        fail "dotnet installation failed. Install manually: https://dotnet.microsoft.com/download"
        return 1
    fi
}

# --- Pandoc Installation (Optional) ---
install_pandoc() {
    step "Checking pandoc (optional: content preview)"

    if command -v pandoc &>/dev/null; then
        local pver_raw pver
        pver_raw="$(pandoc --version 2>/dev/null || true)"
        pver="$(printf '%s\n' "$pver_raw" | sed -n '1p' | grep -oE '[0-9]+\.[0-9]+(\.[0-9]+)?' || echo "unknown")"
        log "pandoc $pver already installed"
        return 0
    fi

    info "Installing pandoc..."
    local ok=true
    case "$PKG_MGR" in
        brew)   brew install pandoc || ok=false ;;
        apt)    (apt_update_once && sudo apt-get install -y -qq pandoc) || ok=false ;;
        dnf)    sudo dnf install -y pandoc || ok=false ;;
        pacman) sudo pacman -S --noconfirm pandoc || ok=false ;;
        zypper) sudo zypper install -y pandoc || ok=false ;;
        apk)    run_apk add --no-cache pandoc || ok=false ;;
        *)
            warn "Cannot auto-install pandoc. Install manually: https://pandoc.org/installing.html"
            return 0
            ;;
    esac

    if $ok && command -v pandoc &>/dev/null; then
        log "pandoc installed"
    else
        warn "pandoc installation failed (optional, will degrade gracefully)"
    fi
}

# --- LibreOffice Installation (Optional) ---
install_soffice() {
    step "Checking LibreOffice/soffice (optional: .doc conversion)"

    if command -v soffice &>/dev/null || command -v libreoffice &>/dev/null; then
        log "LibreOffice/soffice already installed"
        return 0
    fi

    # Also check common install paths
    local soffice_paths=(
        "/usr/bin/soffice"
        "/usr/local/bin/soffice"
        "/opt/libreoffice/program/soffice"
        "/snap/bin/libreoffice"
        "/Applications/LibreOffice.app/Contents/MacOS/soffice"
    )
    for p in "${soffice_paths[@]}"; do
        if [ -x "$p" ]; then
            log "soffice found at $p"
            if [ "$OS" = "macos" ] && [ "$p" = "/Applications/LibreOffice.app/Contents/MacOS/soffice" ]; then
                info "Tip: Add to PATH: ln -s '$p' /usr/local/bin/soffice"
            fi
            return 0
        fi
    done

    info "Installing LibreOffice (this may take a while)..."
    local ok=true
    case "$PKG_MGR" in
        brew)   brew install --cask libreoffice || ok=false ;;
        apt)    (apt_update_once && sudo apt-get install -y -qq libreoffice-writer) || ok=false ;;
        dnf)    sudo dnf install -y libreoffice-writer || ok=false ;;
        pacman) sudo pacman -S --noconfirm libreoffice-still || ok=false ;;
        zypper) sudo zypper install -y libreoffice || ok=false ;;
        apk)    run_apk add --no-cache libreoffice || ok=false ;;
        *)
            warn "Cannot auto-install LibreOffice. Install manually: https://www.libreoffice.org/download/"
            return 0
            ;;
    esac

    if $ok && (command -v soffice &>/dev/null || command -v libreoffice &>/dev/null); then
        log "soffice installed"
    else
        warn "soffice not found after install (optional, .doc conversion unavailable)"
    fi
}

# --- zip/unzip ---
install_zip_tools() {
    step "Checking zip/unzip"

    local need_zip=false need_unzip=false
    command -v zip &>/dev/null   && log "zip already installed"   || need_zip=true
    command -v unzip &>/dev/null && log "unzip already installed" || need_unzip=true

    if ! $need_zip && ! $need_unzip; then
        return 0
    fi

    info "Installing zip/unzip..."
    local ok=true
    case "$PKG_MGR" in
        brew)   brew install zip unzip 2>/dev/null || ok=false ;;
        apt)    (apt_update_once && sudo apt-get install -y -qq zip unzip) || ok=false ;;
        dnf)    sudo dnf install -y zip unzip || ok=false ;;
        pacman) sudo pacman -S --noconfirm zip unzip || ok=false ;;
        zypper) sudo zypper install -y zip unzip || ok=false ;;
        apk)    run_apk add --no-cache zip unzip || ok=false ;;
        *)      warn "Install zip/unzip manually (optional, .NET handles DOCX natively)"; return 0 ;;
    esac

    if ! $ok; then
        warn "zip/unzip installation failed (optional, .NET handles DOCX natively)"
    fi
}

# --- .NET Project Build ---
build_project() {
    step "Building minimax-docx .NET project"

    if [ ! -d "$DOTNET_DIR" ]; then
        fail "Dotnet project directory not found: $DOTNET_DIR"
        return 1
    fi

    info "Restoring NuGet packages..."
    if ! (cd "$DOTNET_DIR" && dotnet restore --verbosity quiet) >>"$LOG_FILE" 2>&1; then
        fail "NuGet restore failed. Check network and $LOG_FILE for details."
        fail "Common causes:"
        fail "  - No internet access (NuGet needs to download packages)"
        fail "  - Corporate proxy blocking nuget.org"
        fail "  - Disk space insufficient"
        echo ""
        fail "Try manually: cd \"$DOTNET_DIR\" && dotnet restore --verbosity detailed"
        return 1
    fi
    log "NuGet packages restored"

    info "Building project..."
    if ! (cd "$DOTNET_DIR" && dotnet build --verbosity quiet --no-restore) >>"$LOG_FILE" 2>&1; then
        fail "Build failed. Check $LOG_FILE for details."
        fail "Try manually: cd \"$DOTNET_DIR\" && dotnet build --verbosity normal"
        return 1
    fi
    log "Project built successfully"
}

# --- Shell Script Permissions ---
fix_permissions() {
    step "Setting script permissions"

    local scripts=(
        "$SCRIPT_DIR/env_check.sh"
        "$SCRIPT_DIR/docx_preview.sh"
        "$SCRIPT_DIR/doc_to_docx.sh"
        "$SCRIPT_DIR/setup.sh"
    )

    for s in "${scripts[@]}"; do
        if [ -f "$s" ]; then
            chmod +x "$s"
            log "chmod +x $(basename "$s")"
        fi
    done
}

# --- NuGet Proxy / Certificate Issues (Corporate Environments) ---
check_nuget_config() {
    step "Checking NuGet configuration"

    local nuget_config="$HOME/.nuget/NuGet/NuGet.Config"
    if [ -f "$nuget_config" ]; then
        log "NuGet config exists: $nuget_config"
    else
        info "No custom NuGet config found (using defaults)"
    fi

    # Test NuGet connectivity (omit -q so grep drains stdin without SIGPIPE under pipefail)
    local nuget_sources
    nuget_sources="$(dotnet nuget list source 2>/dev/null || true)"
    if printf '%s\n' "$nuget_sources" | grep "nuget.org" >/dev/null; then
        log "nuget.org source is configured"
    else
        warn "nuget.org not in sources. Adding..."
        dotnet nuget add source "https://api.nuget.org/v3/index.json" --name "nuget.org" 2>/dev/null || true
    fi
}

# --- Locale / Encoding Check ---
check_locale() {
    step "Checking locale and encoding"

    local effective_locale="${LC_ALL:-${LC_CTYPE:-${LANG:-}}}"

    if [ -n "$effective_locale" ] && printf '%s\n' "$effective_locale" | grep -iE "utf-8|utf8" >/dev/null; then
        log "Locale supports UTF-8: $effective_locale"
    else
        warn "Locale may not support UTF-8: ${effective_locale:-not set}"
        warn "CJK document processing requires UTF-8. Set: export LANG=en_US.UTF-8"
        if [ "$OS" = "linux" ] || [ "$OS" = "wsl" ]; then
            info "To fix permanently: sudo locale-gen en_US.UTF-8 && sudo update-locale LANG=en_US.UTF-8"
        fi
    fi
}

# --- Font Check (for CJK and professional documents) ---
check_fonts() {
    step "Checking fonts for document rendering"

    if [ "$OS" = "macos" ]; then
        # macOS has good CJK support built-in
        log "macOS: built-in CJK font support (PingFang, Hiragino, Apple SD Gothic)"
        log "macOS: built-in Western fonts (Helvetica, Times, Calibri via Office)"
        if [ -d "/Applications/Microsoft Word.app" ] || [ -d "/Applications/Microsoft Office" ]; then
            log "Microsoft Office fonts available (Calibri, Cambria, etc.)"
        else
            warn "Microsoft Office not installed — Calibri/Cambria fonts may be missing"
            info "Documents will render with fallback fonts on this machine"
            info "Recipients with Office installed will see correct fonts"
        fi
    elif [ "$OS" = "linux" ] || [ "$OS" = "wsl" ]; then
        # Capture fc-list output and omit grep -q to avoid SIGPIPE (141) under set -o pipefail
        local missing_fonts=()
        local fonts_out
        fonts_out="$(fc-list 2>/dev/null || true)"

        if ! printf '%s\n' "$fonts_out" | grep -iE "liberation|times new roman|calibri" >/dev/null; then
            missing_fonts+=("Western: liberation-fonts or msttcorefonts")
        fi

        if ! printf '%s\n' "$fonts_out" | grep -iE "noto.*cjk|wqy|simsun|pingfang" >/dev/null; then
            missing_fonts+=("CJK: noto-fonts-cjk or wqy-microhei")
        fi

        if [ ${#missing_fonts[@]} -eq 0 ]; then
            log "Font support looks good"
        else
            warn "Missing fonts may affect document rendering:"
            for f in "${missing_fonts[@]}"; do
                warn "  - $f"
            done
            info "Install fonts:"
            case "$PKG_MGR" in
                apt)
                    info "  sudo apt-get install -y fonts-liberation fonts-noto-cjk"
                    info "  # For MS core fonts: sudo apt-get install -y ttf-mscorefonts-installer"
                    ;;
                dnf)
                    info "  sudo dnf install -y liberation-fonts google-noto-sans-cjk-fonts"
                    ;;
                pacman)
                    info "  sudo pacman -S ttf-liberation noto-fonts-cjk"
                    ;;
                *)
                    info "  Install Liberation Fonts and Noto CJK fonts for your distribution"
                    ;;
            esac
        fi
    fi
}

# --- Verification Run ---
verify_installation() {
    step "Verification Test"

    local test_dir test_output
    test_dir="$(mktemp -d "${TMPDIR:-/tmp}/minimax-docx-setup-test.XXXXXX")"
    test_output="$test_dir/setup-test.docx"

    info "Creating a test document..."
    if (cd "$DOTNET_DIR" && dotnet run --project MiniMaxAIDocx.Cli -- create \
        --type report --output "$test_output" --title "Setup Test") >>"$LOG_FILE" 2>&1; then
        log "Test document created: $test_output"

        # Try preview
        if command -v pandoc &>/dev/null; then
            local pandoc_out preview
            pandoc_out="$(pandoc -f docx -t plain "$test_output" 2>/dev/null || true)"
            preview="$(printf '%s\n' "$pandoc_out" | sed -n '1,5p')"
            if [ -n "$preview" ]; then
                log "Preview working: \"$preview\""
            fi
        fi

        # Cleanup
        rm -rf "$test_dir"
        log "Test passed — minimax-docx is ready to use!"
    else
        rm -rf "$test_dir"
        fail "Test document creation failed. Check $LOG_FILE for details."
        return 1
    fi
}

# --- Summary ---
print_summary() {
    step "Setup Complete"

    local pandoc_summary="not installed (optional)"
    local soffice_summary="not installed (optional)"
    if command -v pandoc &>/dev/null; then
        local p_raw
        p_raw="$(pandoc --version 2>/dev/null || true)"
        pandoc_summary="$(printf '%s\n' "$p_raw" | sed -n '1p' | grep -oE '[0-9]+\.[0-9]+(\.[0-9]+)?' || echo "installed")"
    fi
    local soffice_bin=""
    if command -v soffice &>/dev/null; then
        soffice_bin="$(command -v soffice)"
    elif command -v libreoffice &>/dev/null; then
        soffice_bin="$(command -v libreoffice)"
    else
        for p in \
            "/Applications/LibreOffice.app/Contents/MacOS/soffice" \
            "/usr/bin/soffice" \
            "/usr/local/bin/soffice" \
            "/opt/libreoffice/program/soffice" \
            "/snap/bin/libreoffice"; do
            if [ -x "$p" ]; then
                soffice_bin="$p"
                break
            fi
        done
    fi
    if [ -n "$soffice_bin" ]; then
        local s_raw
        s_raw="$("$soffice_bin" --version 2>/dev/null || true)"
        soffice_summary="$(printf '%s\n' "$s_raw" | grep -oE '[0-9]+\.[0-9]+(\.[0-9]+)?' | sed -n '1p' || echo "installed")"
    fi

    echo ""
    echo "  Environment: $OS ($ARCH)"
    echo "  .NET SDK:    $(dotnet --version 2>/dev/null || echo 'NOT FOUND')"
    echo "  pandoc:      $pandoc_summary"
    echo "  soffice:     $soffice_summary"
    echo "  Project:     $DOTNET_DIR"
    echo ""
    echo "  Usage:"
    echo "    dotnet run --project \"$DOTNET_DIR/MiniMaxAIDocx.Cli\" -- create --type report --output my_report.docx"
    echo "    bash \"$SCRIPT_DIR/env_check.sh\"     # Quick environment check"
    echo ""
    echo "  Log file: $LOG_FILE"
}

# --- Main ---
main() {
    # Parse arguments before touching log file
    local SKIP_OPTIONAL=false
    local SKIP_VERIFY=false
    for arg in "$@"; do
        case "$arg" in
            --minimal)      SKIP_OPTIONAL=true ;;
            --skip-verify)  SKIP_VERIFY=true ;;
            --help|-h)
                echo "Usage: setup.sh [options]"
                echo "  --minimal       Only install critical dependencies (skip pandoc, soffice, fonts)"
                echo "  --skip-verify   Skip the verification test at the end"
                echo "  --help          Show this help"
                exit 0
                ;;
        esac
    done

    echo "============================================"
    echo "  minimax-docx Setup & Initialization"
    echo "  $(date '+%Y-%m-%d %H:%M:%S')"
    echo "============================================"

    : > "$LOG_FILE"  # Clear log

    detect_platform

    install_dotnet
    install_zip_tools

    if ! $SKIP_OPTIONAL; then
        install_pandoc
        install_soffice
        check_fonts
    fi

    check_locale
    check_nuget_config
    fix_permissions
    build_project

    if ! $SKIP_VERIFY; then
        verify_installation
    fi

    print_summary
}

main "$@"
