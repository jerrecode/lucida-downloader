#!/bin/sh
set -eu
cd "$(dirname "$0")"
npm ci --ignore-scripts --no-audit
cp node_modules/lucida/build/index.js lucida.mjs
cp node_modules/lucida/LICENSE.md Lucida-LICENSE.md
