#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../web"
node_modules/.bin/vue-tsc --noEmit
node_modules/.bin/esbuild module-tests.ts --bundle --platform=node --format=cjs --log-level=error | node
