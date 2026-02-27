#!/usr/bin/env bash
# setup-hooks.sh — Install git hooks for the public repo
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
HOOKS_DIR="$REPO_ROOT/.git/hooks"

echo "Installing git hooks..."

# Create pre-commit hook
cat > "$HOOKS_DIR/pre-commit" << 'HOOK'
#!/usr/bin/env bash
# Pre-commit hook: run sanitization check on staged files
echo "Running sanitization check..."
bash scripts/sanitize-check.sh --staged
HOOK

chmod +x "$HOOKS_DIR/pre-commit"

echo "Git hooks installed:"
echo "  - pre-commit: sanitization check"
echo ""
echo "Done! Commits will now be checked for prohibited content."
