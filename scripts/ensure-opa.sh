#!/usr/bin/env sh
set -eu

VERSION="${OPA_VERSION:-1.17.0}"
SCRIPT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
REPO_ROOT=$(CDPATH= cd -- "$SCRIPT_DIR/.." && pwd)
INSTALL_ROOT="${OPA_INSTALL_ROOT:-$REPO_ROOT/.tools/opa}"
OPA_EXE="$INSTALL_ROOT/opa"

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64)
    ASSET="opa_darwin_arm64_static"
    SHA256="7d7debaf10bba97d32b7e67b7f8ce128c92e911b82e3c6cec24b95c34f8a5003"
    ;;
  Darwin-x86_64)
    ASSET="opa_darwin_amd64"
    SHA256="088f6c9d8c7b0e2ee0bee450cba7599953e3167649f3623019bada67a26229a4"
    ;;
  Linux-x86_64)
    ASSET="opa_linux_amd64_static"
    SHA256="e83da46804832578e9d9e1733dffbe4d3b5f8cc9c26eb124da9ceea4abfe189f"
    ;;
  Linux-aarch64|Linux-arm64)
    ASSET="opa_linux_arm64_static"
    SHA256="9d8d4d18e4240e61d6259381066080420441a498f559bcb3a24f7561f76e25eb"
    ;;
  *)
    echo "Unsupported OPA platform: $(uname -s)-$(uname -m)" >&2
    exit 1
    ;;
esac

mkdir -p "$INSTALL_ROOT"

if [ ! -x "$OPA_EXE" ]; then
  URL="https://github.com/open-policy-agent/opa/releases/download/v${VERSION}/${ASSET}"
  echo "Downloading OPA ${VERSION} for $(uname -s)-$(uname -m)..."
  curl -fsSL "$URL" -o "$OPA_EXE.tmp"

  if command -v sha256sum >/dev/null 2>&1; then
    printf '%s  %s\n' "$SHA256" "$OPA_EXE.tmp" | sha256sum -c -
  else
    ACTUAL=$(shasum -a 256 "$OPA_EXE.tmp" | awk '{print $1}')
    [ "$ACTUAL" = "$SHA256" ] || {
      echo "OPA checksum mismatch: expected $SHA256, got $ACTUAL" >&2
      rm -f "$OPA_EXE.tmp"
      exit 1
    }
  fi

  mv "$OPA_EXE.tmp" "$OPA_EXE"
  chmod +x "$OPA_EXE"
fi

echo "OPA is ready at $OPA_EXE"
"$OPA_EXE" version
