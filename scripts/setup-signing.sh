#!/bin/bash
# Run once, on your Mac. Creates the certificate release builds are signed with and stores it as
# two secrets on the GitHub repository. macOS ties the Accessibility grant to this certificate,
# so updates keep the permission. Needs: openssl, gh (signed in).
# The private key is never written into the repository; keep the printed backup somewhere safe.
set -euo pipefail
name="HacKey Release Signing"
repo="${1:-harshakondreddy/HacKey}"
dir="$(mktemp -d)"
trap 'rm -rf "$dir"' EXIT
command -v gh >/dev/null || { echo "install gh first: brew install gh && gh auth login" >&2; exit 1; }
if gh secret list -R "$repo" | grep -q '^SIGNING_P12'; then
  echo "SIGNING_P12 already exists on $repo. Replacing it would lose everyone's permission; delete it first if you mean to." >&2
  exit 1
fi
cat > "$dir/cert.cnf" <<CNF
[req]
distinguished_name = dn
x509_extensions = ext
prompt = no
[dn]
CN = $name
[ext]
basicConstraints = critical,CA:false
keyUsage = critical,digitalSignature
extendedKeyUsage = critical,codeSigning
CNF
/usr/bin/openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -config "$dir/cert.cnf" -keyout "$dir/key.pem" -out "$dir/cert.pem"
password="$(/usr/bin/openssl rand -hex 24)"
/usr/bin/openssl pkcs12 -export -inkey "$dir/key.pem" -in "$dir/cert.pem" -name "$name" -out "$dir/cert.p12" -passout "pass:$password"
base64 < "$dir/cert.p12" | gh secret set SIGNING_P12 -R "$repo"
printf '%s' "$password" | gh secret set SIGNING_P12_PASSWORD -R "$repo"
backup="$HOME/hacKey-signing-backup.p12"
cp "$dir/cert.p12" "$backup"
chmod 600 "$backup"
echo "Done. Backup: $backup   password: $password"
echo "Store both in your password manager, then delete the file."
