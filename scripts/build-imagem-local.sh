#!/usr/bin/env bash
# =============================================================================
# Builda a imagem do portal LOCALMENTE, a partir do monorepo gow-academy-k8s,
# usando a gow-garage-ui da pasta ../ui-lib (e não do GitHub). Não faz push.
#
#   ./scripts/build-imagem-local.sh            # imagem gow-garage-portal:local
#   IMAGEM=minha:tag ./scripts/build-imagem-local.sh
#
# Precisa de podman ou docker. A lib precisa estar buildada (ui-lib/dist).
# No repo publicado (gow-garage-portal) basta "docker build ." — lá a
# dependência é github:<owner>/gow-garage-ui#v1.0.1.
# =============================================================================
set -euo pipefail
PORTAL="$(cd "$(dirname "$0")/.." && pwd)"
UI_LIB="$(cd "$PORTAL/../ui-lib" && pwd)"
IMAGEM="${IMAGEM:-gow-garage-portal:local}"
MOTOR="$(command -v podman || command -v docker)"

[[ -f "$UI_LIB/dist/gow-garage-ui.js" ]] || { echo "Falta $UI_LIB/dist — rode 'npm run build' na ui-lib."; exit 1; }

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

# Copia o portal (sem node_modules/bin/obj) e coloca a lib em frontend/vendor/
tar -C "$PORTAL" --exclude=node_modules --exclude=bin --exclude=obj --exclude=dist -cf - . | tar -C "$TMP" -xf -
mkdir -p "$TMP/frontend/vendor/gow-garage-ui"
cp -r "$UI_LIB/package.json" "$UI_LIB/dist" "$TMP/frontend/vendor/gow-garage-ui/"
sed -i 's#"gow-garage-ui": *"[^"]*"#"gow-garage-ui": "file:vendor/gow-garage-ui"#' "$TMP/frontend/package.json"
rm -f "$TMP/frontend/package-lock.json"

"$MOTOR" build -t "$IMAGEM" "$TMP"
echo "OK: imagem $IMAGEM"
