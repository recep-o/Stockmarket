#!/usr/bin/env bash
set -euo pipefail
cert_dir=${1:-.local/tls}
mkdir -p "$cert_dir"
if [[ -e "$cert_dir/privkey.pem" || -e "$cert_dir/fullchain.pem" ]]; then
  echo 'Certificate files already exist; refusing to overwrite.' >&2
  exit 1
fi
umask 077
openssl req -x509 -newkey rsa:3072 -sha256 -nodes -days 30 \
  -subj '/CN=localhost' -addext 'subjectAltName=DNS:localhost,IP:127.0.0.1' \
  -keyout "$cert_dir/privkey.pem" -out "$cert_dir/fullchain.pem"
printf 'Local-only certificate created in %s. Trust this certificate explicitly for local testing.\n' "$cert_dir"
