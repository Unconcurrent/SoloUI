#!/usr/bin/env bash
# Build qjs.lib for Native AOT and qjs.dll for normal Windows .NET execution.
# XWIN_ROOT is the SDK directory populated by cargo-xwin (crt/ and sdk/ children).
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
QJS_VERSION="${QJS_VERSION:-0.16.2}"
SRC="${QJS_SRC:-$HERE/.src/quickjs-$QJS_VERSION}"
: "${XWIN_ROOT:?Set XWIN_ROOT to the cargo-xwin SDK directory}"
OUT="$HERE/win-x64"
OBJ="$HERE/.obj/win-x64"
mkdir -p "$OUT" "$OBJ"
if [ ! -f "$SRC/quickjs.c" ]; then
  if [ -n "${QJS_SRC:-}" ]; then
    echo "QuickJS source missing: $QJS_SRC" >&2
    exit 1
  fi
  mkdir -p "$HERE/.src"
  curl -fsSL "https://codeload.github.com/quickjs-ng/quickjs/tar.gz/refs/tags/v$QJS_VERSION" | tar xz -C "$HERE/.src"
fi
FLAGS=(--target=x86_64-pc-windows-msvc /O2 /Gy /Gw /MT /std:c11 /DQUICKJS_NG_BUILD /DNDEBUG
  /clang:-ffile-prefix-map="$HERE"=/src/quickjs /clang:-ffile-prefix-map="$HOME"=/build/home
  /I"$SRC" /I"$HERE" /imsvc"$XWIN_ROOT/crt/include"
  /imsvc"$XWIN_ROOT/sdk/include/ucrt" /imsvc"$XWIN_ROOT/sdk/include/um" /imsvc"$XWIN_ROOT/sdk/include/shared")
OBJECTS=()
for source in "$SRC/quickjs.c" "$SRC/libregexp.c" "$SRC/libunicode.c" "$SRC/dtoa.c"; do
  object="$OBJ/$(basename "${source%.c}").obj"
  clang-cl "${FLAGS[@]}" /c /Fo"$object" -- "$source"
  OBJECTS+=("$object")
done
clang-cl "${FLAGS[@]}" /DQJS_STATIC /c /Fo"$OBJ/qjs_shim_static.obj" -- "$HERE/qjs_shim.c"
llvm-lib /OUT:"$OBJ/qjs.lib" "${OBJECTS[@]}" "$OBJ/qjs_shim_static.obj"

clang-cl "${FLAGS[@]}" /c /Fo"$OBJ/qjs_shim_dll.obj" -- "$HERE/qjs_shim.c"
lld-link /DLL /MACHINE:X64 /Brepro "/OUT:$OBJ/qjs.dll" "/IMPLIB:$OBJ/qjs-import.lib" \
  "/LIBPATH:$XWIN_ROOT/crt/lib/x86_64" "/LIBPATH:$XWIN_ROOT/sdk/lib/ucrt/x86_64" \
  "/LIBPATH:$XWIN_ROOT/sdk/lib/um/x86_64" "${OBJECTS[@]}" "$OBJ/qjs_shim_dll.obj" kernel32.lib
mv "$OBJ/qjs.lib" "$OBJ/qjs.dll" "$OUT/"
