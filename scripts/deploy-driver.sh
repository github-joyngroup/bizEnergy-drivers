#!/usr/bin/env bash
# deploy-driver.sh — Build and run a driver as a Docker container
# Usage: bash scripts/deploy-driver.sh <driver-name> [--run]
#
# Examples:
#   bash scripts/deploy-driver.sh SkeletonDriver
#   bash scripts/deploy-driver.sh OcppSimulator --run

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

DRIVER_NAME="${1:?Usage: deploy-driver.sh <driver-name> [--run]}"
RUN_FLAG="${2:-}"

DRIVER_DIR="$REPO_ROOT/examples/$DRIVER_NAME"
IMAGE_NAME="bizenergy-driver-$(echo "$DRIVER_NAME" | tr '[:upper:]' '[:lower:]')"

if [ ! -d "$DRIVER_DIR" ]; then
    echo "Error: Driver directory not found: $DRIVER_DIR"
    echo "Available drivers:"
    ls "$REPO_ROOT/examples/"
    exit 1
fi

if [ ! -f "$DRIVER_DIR/Dockerfile" ]; then
    echo "Error: No Dockerfile found in $DRIVER_DIR"
    echo "Create a Dockerfile first. See examples/SkeletonDriver/Dockerfile for reference."
    exit 1
fi

echo "Building Docker image: $IMAGE_NAME"
docker build -f "$DRIVER_DIR/Dockerfile" -t "$IMAGE_NAME" "$REPO_ROOT"

echo ""
echo "Image built: $IMAGE_NAME"

if [ "$RUN_FLAG" = "--run" ]; then
    echo "Starting container..."
    docker run --rm -it \
        --name "$IMAGE_NAME" \
        -e "Driver__SiteId=${BIZENERGY_SITE_ID:-YOUR_SITE_ID}" \
        -e "Driver__ApiKey=${BIZENERGY_API_KEY:-YOUR_API_KEY}" \
        -e "Driver__CloudUrl=${BIZENERGY_CLOUD_URL:-https://your-bizenergy-instance.com}" \
        "$IMAGE_NAME"
else
    echo ""
    echo "To run the driver:"
    echo "  docker run --rm -it \\"
    echo "    -e Driver__SiteId=YOUR_SITE_ID \\"
    echo "    -e Driver__ApiKey=YOUR_API_KEY \\"
    echo "    -e Driver__CloudUrl=https://your-bizenergy-instance.com \\"
    echo "    $IMAGE_NAME"
fi
