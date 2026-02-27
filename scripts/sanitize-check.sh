#!/usr/bin/env bash
# sanitize-check.sh — Scan files for prohibited content before committing to public repo
# Run as: bash scripts/sanitize-check.sh [--all | --staged]
# Default: --staged (for pre-commit hook)

set -euo pipefail

RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
NC='\033[0m'

MODE="${1:---staged}"
FOUND=0
WARNINGS=0

# Create temp file with file list
FILELIST=$(mktemp)
trap "rm -f $FILELIST" EXIT

if [ "$MODE" = "--all" ]; then
    find . -type f \( -name '*.cs' -o -name '*.csproj' -o -name '*.json' -o -name '*.yml' -o -name '*.yaml' -o -name '*.md' -o -name '*.sh' -o -name '*.ps1' -o -name '*.txt' -o -name '*.xml' -o -name '*.props' -o -name '*.env*' -o -name 'Dockerfile*' \) \
        ! -path './.git/*' ! -path '*/bin/*' ! -path '*/obj/*' ! -path '*/node_modules/*' \
        ! -name 'sanitize-check.sh' ! -name 'sanitize-check.ps1' ! -name 'SanitizationTests.cs' \
        > "$FILELIST"
elif [ "$MODE" = "--staged" ]; then
    git diff --cached --name-only --diff-filter=ACM 2>/dev/null | \
        grep -v 'sanitize-check\.' | \
        grep -v 'SanitizationTests\.cs' > "$FILELIST" || true
else
    echo "Usage: $0 [--all | --staged]"
    exit 1
fi

FILE_COUNT=$(wc -l < "$FILELIST" | tr -d ' ')
if [ "$FILE_COUNT" = "0" ]; then
    echo -e "${GREEN}No files to check.${NC}"
    exit 0
fi

echo "Sanitization check — scanning $FILE_COUNT files..."
echo ""

check_pattern() {
    local category="$1"
    local pattern="$2"
    local description="$3"
    local severity="${4:-ERROR}"

    local matches
    matches=$(grep -rnEi "$pattern" --include='*' -f /dev/null $(cat "$FILELIST") 2>/dev/null || true)
    if [ -n "$matches" ]; then
        while IFS= read -r match; do
            if [ "$severity" = "ERROR" ]; then
                echo -e "${RED}[BLOCKED]${NC} $category: $description"
                echo "  $match"
                echo ""
                FOUND=$((FOUND + 1))
            else
                echo -e "${YELLOW}[WARNING]${NC} $category: $description"
                echo "  $match"
                echo ""
                WARNINGS=$((WARNINGS + 1))
            fi
        done <<< "$matches"
    fi
}

# Use xargs+grep for efficiency
check_files() {
    local category="$1"
    local pattern="$2"
    local description="$3"
    local severity="${4:-ERROR}"

    local matches
    matches=$(cat "$FILELIST" | xargs grep -nEi "$pattern" 2>/dev/null || true)
    if [ -n "$matches" ]; then
        while IFS= read -r match; do
            [ -z "$match" ] && continue
            if [ "$severity" = "ERROR" ]; then
                echo -e "${RED}[BLOCKED]${NC} $category: $description"
                echo "  $match"
                echo ""
                FOUND=$((FOUND + 1))
            else
                echo -e "${YELLOW}[WARNING]${NC} $category: $description"
                echo "  $match"
                echo ""
                WARNINGS=$((WARNINGS + 1))
            fi
        done <<< "$matches"
    fi
}

# Category 1: API Keys & Tokens
check_files "API Keys" 'sk-[a-zA-Z0-9]{20,}' "OpenAI/Anthropic API key pattern"
check_files "API Keys" 'Bearer\s+[a-zA-Z0-9\-._~+/]{20,}' "Bearer token"

# Category 2: Passwords & Secrets
check_files "Secrets" 'password\s*[:=]\s*"[^"]*[^{}]"' "Hardcoded password"
check_files "Secrets" 'secret\s*[:=]\s*"[^"]*[^{}]"' "Hardcoded secret"
check_files "Secrets" 'JWT_SECRET\s*=' "JWT secret"

# Category 3: Connection Strings
check_files "Connection" 'Host=.*Password=' "PostgreSQL connection string"
check_files "Connection" 'Server=.*User Id=' "SQL connection string"

# Category 4: Hardware IDs (EO charger addresses — NEVER publish)
check_files "Hardware IDs" 'EC99F467|EC99FBB6|EC9A0DDB|126BF82F|126BC2A1' "EO charger address"

# Category 5: Internal URLs
check_files "Internal URLs" 'infosistema\.com' "Internal company URL"
check_files "Internal URLs" 'joyngroup' "Internal group reference"

# Category 6: Private IP Addresses
check_files "Private IPs" '192\.168\.[0-9]+\.[0-9]+' "Private IP (192.168.x.x)" "WARNING"
check_files "Private IPs" '10\.[0-9]+\.[0-9]+\.[0-9]+' "Private IP (10.x.x.x)" "WARNING"

# Category 7: EO Protocol (NEVER publish)
check_files "EO Protocol" '0x810F|0x8101|0x0002.*RegStatus' "EO register address"
check_files "EO Protocol" 'DEADDEAD' "EO magic value"
check_files "EO Protocol" 'EoProtocol|EoPacket|EoStatusDecoder' "EO protocol class"
check_files "EO Protocol" 'EoHub|EoDriver|EoCharger' "EO driver reference"

# Category 8: File Paths
check_files "File Paths" 'C:\\\\Users\\\\' "Windows user path"
check_files "File Paths" '/home/[a-z]+/' "Linux home path"

# Category 9: OAuth Credentials
check_files "OAuth" 'GOOGLE_CLIENT_SECRET|MICROSOFT_CLIENT_SECRET' "OAuth env var"

# Category 10: Certificate Content
check_files "Certificates" 'BEGIN (RSA |EC )?PRIVATE KEY' "Private key content"

# Category 11: Docker Registry
check_files "Docker Registry" 'gcr\.io/|docker\.pkg\.github\.com/' "Private Docker registry"

# Category 12: Internal Email
check_files "Email" '[a-z]+@infosistema\.com' "Internal email address"
check_files "Email" '[a-z]+@joyngroup\.' "Internal email address"

# ──────────────────────────────────────────────────
# Summary
# ──────────────────────────────────────────────────
echo "━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━"
if [ $FOUND -gt 0 ]; then
    echo -e "${RED}BLOCKED: $FOUND prohibited pattern(s) found.${NC}"
    echo "Fix these issues before committing to the public repo."
    exit 1
elif [ $WARNINGS -gt 0 ]; then
    echo -e "${YELLOW}PASSED with $WARNINGS warning(s). Review before publishing.${NC}"
    exit 0
else
    echo -e "${GREEN}PASSED: No prohibited content found.${NC}"
    exit 0
fi
