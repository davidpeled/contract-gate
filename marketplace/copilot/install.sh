#!/usr/bin/env bash
# Copies the Contract Gate Copilot agent, instructions, prompt and skills into a target repository.
#   marketplace/copilot/install.sh /path/to/your/repo
set -euo pipefail
target="${1:?usage: install.sh <target repository>}"
src="$(cd "$(dirname "$0")" && pwd)/.github"
mkdir -p "$target/.github"
cp -R "$src/." "$target/.github/"
echo "Installed Contract Gate Copilot customizations into $target/.github"
