#!/bin/bash
# stage.sh <site-dir>: builds the koans site as static files in <site-dir>:
# the published .NET app, PGlite, the compiler's reference assemblies and course.json.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../.." && pwd)"
site=$1
mkdir -p "$site"
# A fresh publish folder: publishing into an old one keeps the old hashed files.
pub=$(mktemp -d)
trap 'rm -rf "${pub:?}"' EXIT
dotnet publish "$here/Koans.Browser.Host" -c Release -o "$pub" -v q
rsync -a --delete "$pub/wwwroot/" "$site/"
# The editor (CodeMirror and its Vim mode), bundled into one module.
(cd "$here" && [ -d node_modules/@codemirror/view ] || npm install --no-audit --no-fund --silent)
"$here/node_modules/.bin/esbuild" "$here/editor/editor.js" --bundle --format=esm --splitting --minify --log-level=warning --chunk-names=editor-[name]-[hash] --outdir="$site"
rsync -a --delete --exclude "*.map" --exclude "*.tar.gz" "$here/node_modules/@electric-sql/pglite/dist/" "$site/pglite/"
mkdir -p "$site/refs"
# The runtime's reference assemblies, from the SDK that published, at the
# version the publish targets: the page runs that runtime, so the compiler in
# it references the same one (a newer SDK carries a newer pack).
prop() { dotnet msbuild "$here/Koans.Browser.Host" -getProperty:"$1"; }
refs="$(prop NetCoreTargetingPackRoot)/Microsoft.NETCore.App.Ref/$(prop BundledNETCoreAppPackageVersion)/ref/$(prop TargetFramework)"
if ! compgen -G "$refs/*.dll" > /dev/null; then
  echo "stage.sh: no reference assemblies in $refs, the pack of the runtime this SDK ($(dotnet --version)) publishes for" >&2
  exit 1
fi
cp "$refs"/*.dll "$site/refs/"
# The compiler references what the page runs: FSharp.Core, Plasm and the koans' runtime.
# (Published assemblies carry a content hash: <name>.<hash>.dll.)
for dll in FSharp.Core Plasm.Annotations Plasm Plasm.Koans.Core; do
  file=$(ls "$site/_framework" | grep -E "^${dll//./\\.}\.[a-z0-9]+\.dll$")
  cp "$site/_framework/$file" "$site/refs/$dll.dll"
done
# Their doc comments, for the editor's hover (the compiler reads <name>.xml).
cp "$root/src/Plasm/bin/Release/net11.0/Plasm.xml" "$root/src/Plasm.Annotations/bin/Release/net11.0/Plasm.Annotations.xml" "$root/koans/Plasm.Koans.Core/bin/Release/net11.0/Plasm.Koans.Core.xml" "$site/refs/"
# What only the code shown under Given needs, for the compiler to say what a
# name in it is: Plasm.Postgres, which Starting.fs starts the repo with. Named
# given.<name>, so a koan does not compile against it.
dotnet build "$root/src/Plasm.Postgres" -c Release -v q > /dev/null
cp "$root/src/Plasm.Postgres/bin/Release/net11.0/Plasm.Postgres.dll" "$site/refs/given.Plasm.Postgres.dll"
cp "$root/src/Plasm.Postgres/bin/Release/net11.0/Plasm.Postgres.xml" "$site/refs/given.Plasm.Postgres.xml"
dotnet run --project "$root/koans/Plasm.Koans" -- --course "$site/course.json" > /dev/null
# Plasm's acceptance specification, which each koan links to.
mkdir -p "$site/spec" && cp "$root"/features/*.feature "$site/spec/"
# Name the references by content, precompress, and list every file for offline use.
node "$here/seal.mjs" "$site" > /dev/null
echo "staged $site"
