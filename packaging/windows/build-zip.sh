#!/bin/bash
# packaging/windows/build-zip.sh 1.4.1 : builds output/windows/<name>-<version>-Windows-x64.zip.
# Runs on macOS and in Git Bash. The app carries its own .NET and ASP.NET, so nothing has to be installed.
# The executable is not code signed. The name comes from AppDisplayName in PocketFull.UI.csproj.
set -euo pipefail
cd "$(dirname "$0")/../.."
version="${1:?Sürüm verin, örneğin: packaging/windows/build-zip.sh 1.4.1}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Geçersiz sürüm: $version" >&2; exit 1; }
project="PocketFull.UI/PocketFull.UI.csproj"
name="$(dotnet msbuild "$project" -getProperty:AppDisplayName | tr -d '\r')"
[[ -n "$name" ]] || { echo "AppDisplayName okunamadı: $project" >&2; exit 1; }
target="output/windows/$name-$version-Windows-x64.zip"
[[ ! -e "$target" ]] || { echo "Zaten var, üzerine yazılmadı: $target" >&2; exit 1; }

# macOS has zip. Git Bash does not, but Windows ships a tar that writes zip files.
if command -v zip >/dev/null; then
  archiver=zip
else
  archiver="$(cygpath -u "${SYSTEMROOT:-C:\\Windows}")/System32/tar.exe"
  [[ -x "$archiver" ]] || { echo "ZIP oluşturacak araç yok: zip veya Windows tar.exe gerekli." >&2; exit 1; }
fi

work="$(mktemp -d "${TMPDIR:-/tmp}/pocketfull-zip.XXXXXX")"
echo "Çalışma klasörü: $work"
app="$work/zip/$name"
mkdir -p "$app" output/windows
# One MSBuild node: with several, a publish that lost its worker nodes was seen to exit 0 without output.
dotnet publish "$project" -c Release -r win-x64 --self-contained true \
  -p:DebugType=none -p:DebugSymbols=false -p:Version="$version" -o "$app" -m:1 --disable-build-servers
[[ -f "$app/PocketFull.UI.exe" ]] || { echo "dotnet publish çıktı üretmedi." >&2; exit 1; }
# The .exe is only the launcher and still loads PocketFull.UI.dll, so it can be renamed.
mv "$app/PocketFull.UI.exe" "$app/$name.exe"
# DebugType=none does not cover the symbol files of the native packages, about 100 MB of them.
find "$app" -name '*.pdb' -delete

for file in "$name.exe" PocketFull.UI.dll coreclr.dll hostfxr.dll Microsoft.AspNetCore.dll \
    e_sqlite3.dll libSkiaSharp.dll libHarfBuzzSharp.dll av_libglesv2.dll; do
  [[ -f "$app/$file" ]] || { echo "Pakette eksik dosya: $file" >&2; exit 1; }
done

# Build the archive aside first, so a failed run never leaves a half written file at the target.
archive="$work/package.zip"
if [[ "$archiver" == zip ]]; then
  (cd "$work/zip" && zip -qr "$archive" "$name")
  zip -T "$archive"
else
  "$archiver" -a -cf "$(cygpath -w "$archive")" -C "$(cygpath -w "$work/zip")" "$name"
fi
[[ ! -e "$target" ]] || { echo "Zaten var, üzerine yazılmadı: $target" >&2; exit 1; }
mv "$archive" "$target"
if command -v shasum >/dev/null; then shasum -a 256 "$target"; else sha256sum "$target"; fi
