#!/usr/bin/env bash
# Gera o pacote .deb do LenoPass (amd64, Native AOT) em dist/.
# Uso: packaging/build-deb.sh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/src/LenoPass/LenoPass.csproj"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$PROJECT")"
ARCH="amd64"
PKG="lenopass_${VERSION}_${ARCH}"
BUILD="$ROOT/dist/build/$PKG"
PUBLISH="$ROOT/dist/publish"
OUT="$ROOT/dist/$PKG.deb"

echo "==> LenoPass $VERSION"
rm -rf "$BUILD" "$PUBLISH"
mkdir -p "$BUILD/DEBIAN" "$BUILD/usr/lib/LenoPass" "$BUILD/usr/bin" \
         "$BUILD/usr/share/applications" "$BUILD/usr/share/doc/LenoPass"

echo "==> Compilando (Native AOT)"
dotnet publish "$PROJECT" -c Release -r linux-x64 -o "$PUBLISH" --nologo -v quiet

# Binário e bibliotecas nativas (sem os símbolos de depuração .dbg)
install -m 755 "$PUBLISH/LenoPass" "$BUILD/usr/lib/LenoPass/LenoPass"
install -m 644 "$PUBLISH/"*.so "$BUILD/usr/lib/LenoPass/"
ln -s ../lib/LenoPass/LenoPass "$BUILD/usr/bin/LenoPass"

# Ícones (gerados a partir do logo, em packaging/icons)
for icon in "$ROOT"/packaging/icons/*.png; do
  size="$(basename "$icon" .png)"
  install -Dm 644 "$icon" "$BUILD/usr/share/icons/hicolor/${size}x${size}/apps/LenoPass.png"
done

cat > "$BUILD/usr/share/applications/LenoPass.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=LenoPass
GenericName=Gerenciador de senhas
Comment=Suas senhas cifradas, sincronizadas com o seu servidor
Exec=/usr/bin/LenoPass
Icon=LenoPass
Terminal=false
Categories=Utility;Security;
Keywords=senha;password;cofre;vault;2fa;
StartupWMClass=LenoPass
DESKTOP

# Licença no formato de copyright do Debian
{
  echo "Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/"
  echo "Upstream-Name: LenoPass"
  echo
  echo "Files: *"
  echo "Copyright: 2026 Renan Nunes"
  echo "License: MIT"
  sed -n '3,$p' "$ROOT/LICENSE" | sed 's/^$/./; s/^/ /'
} > "$BUILD/usr/share/doc/LenoPass/copyright"

SIZE_KB="$(du -sk "$BUILD/usr" | cut -f1)"
cat > "$BUILD/DEBIAN/control" <<CONTROL
Package: lenopass
Version: $VERSION
Architecture: $ARCH
Maintainer: Renan Nunes <renan@lenopass.invalid>
Installed-Size: $SIZE_KB
Depends: libc6, libssl3 | libssl1.1, libx11-6, libxrandr2, libxi6, libxcursor1, libxext6, libice6, libsm6, libfontconfig1, zlib1g
Section: utils
Priority: optional
Homepage: https://github.com
Description: Gerenciador de senhas com sincronização no seu servidor
 Cofre cifrado no aparelho (Argon2id + AES-256-GCM), sincronizado com um
 servidor próprio, com verificação em duas etapas e códigos de recuperação.
CONTROL

# Permissões padrão do Debian (independente do umask): 755 diretórios/executáveis, 644 arquivos
chmod -R u=rwX,go=rX "$BUILD"
chmod 755 "$BUILD/usr/lib/LenoPass/LenoPass"

echo "==> Empacotando"
dpkg-deb --root-owner-group --build "$BUILD" "$OUT" >/dev/null
echo "==> Pronto: $OUT ($(du -h "$OUT" | cut -f1))"
