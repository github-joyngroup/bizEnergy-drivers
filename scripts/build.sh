#!/usr/bin/env bash
# build.sh — Build all projects in the BizEnergy Driver SDK repo
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

CONFIG="${1:-Release}"

echo "Building BizEnergy Driver SDK ($CONFIG)..."
dotnet build "$REPO_ROOT/BizEnergy.Drivers.sln" --configuration "$CONFIG"

echo ""
echo "Build complete!"
