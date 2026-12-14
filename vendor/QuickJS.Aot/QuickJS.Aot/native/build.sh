#!/usr/bin/env bash
# Builds quickjs-ng + qjs_shim into libqjs.so (for JIT/dev/tests) and libqjs.a (linked statically
# into Native AOT publishes) for each runtime identifier. macOS uses libqjs.dylib in place of libqjs.so.
#
#   native/build.sh                 # linux-x64 (host) and linux-arm (needs ~/sysroots/linux-arm)
#   native/build.sh linux-x64       # one RID
#   native/build.sh osx-arm64       # Apple clang and SDK
#   QJS_SRC=/path/to/quickjs-ng native/build.sh
#   CC=gcc AR=ar STRIP=strip native/build.sh linux-x64
#
# Output: native/<rid>/libqjs.{so,a}. quickjs-ng is downloaded once into native/.src/.
set -euo pipefail

HERE=$(cd "$(dirname "$0")" && pwd)
QJS_VERSION="${QJS_VERSION:-0.16.2}"
SRC="${QJS_SRC:-$HERE/.src/quickjs-$QJS_VERSION}"
HOST_CC="${CC:-clang}"
ARCHIVER="${AR:-llvm-ar}"
STRIPPER="${STRIP:-llvm-strip}"
RIDS=("$@")
[ ${#RIDS[@]} -gt 0 ] || RIDS=(linux-x64 linux-arm)

if [ ! -d "$SRC" ]; then
  mkdir -p "$HERE/.src"
  echo "downloading quickjs-ng v$QJS_VERSION"
  curl -fsSL "https://codeload.github.com/quickjs-ng/quickjs/tar.gz/refs/tags/v$QJS_VERSION" | tar xz -C "$HERE/.src"
fi

SOURCES=(quickjs.c libregexp.c libunicode.c dtoa.c)
CFLAGS_COMMON=(-O3 -g0 -ffunction-sections -fdata-sections -ffile-prefix-map="$HERE"=/src/quickjs -ffile-prefix-map="$HOME"=/build/home -fPIC -std=gnu11 -D_GNU_SOURCE -DQUICKJS_NG_BUILD -DNDEBUG -fvisibility=hidden -fno-strict-aliasing -I"$SRC" -I"$HERE")

for RID in "${RIDS[@]}"; do
  case "$RID" in
    linux-x64)
      COMPILER=("$HOST_CC")
      ;;
    linux-arm)
      SYSROOT="${SYSROOT:-$HOME/sysroots/linux-arm}"
      COMPILER=(clang --target=armv7-linux-gnueabihf --sysroot="$SYSROOT" -mfpu=vfpv3-d16 -mfloat-abi=hard -fuse-ld=lld)
      ;;
    osx-arm64)
      COMPILER=(xcrun clang -arch arm64 -mmacosx-version-min=12.0)
      ;;
    linux-arm64)
      SYSROOT="${SYSROOT:-$HOME/sysroots/linux-arm64}"
      COMPILER=(clang --target=aarch64-linux-gnu --sysroot="$SYSROOT" -fuse-ld=lld)
      ;;
    *)
      echo "unknown RID $RID" >&2; exit 2
      ;;
  esac

  OUT="$HERE/$RID"
  OBJ="$HERE/.obj/$RID"
  rm -rf "$OBJ"; mkdir -p "$OBJ" "$OUT"
  echo "== $RID"
  for f in "${SOURCES[@]}"; do
    echo "   cc $f"
    "${COMPILER[@]}" "${CFLAGS_COMMON[@]}" -c "$SRC/$f" -o "$OBJ/${f%.c}.o"
  done
  echo "   cc qjs_shim.c"
  "${COMPILER[@]}" "${CFLAGS_COMMON[@]}" -c "$HERE/qjs_shim.c" -o "$OBJ/qjs_shim.o"

  if [[ "$RID" == osx-arm64 ]]; then
    xcrun ar rcs "$OUT/libqjs.a" "$OBJ"/*.o
    "${COMPILER[@]}" -dynamiclib -Wl,-install_name,@rpath/libqjs.dylib -o "$OUT/libqjs.dylib" "$OBJ"/*.o
    ls -la "$OUT"
    continue
  fi

  "$ARCHIVER" rcs "$OUT/libqjs.a" "$OBJ"/*.o
  "${COMPILER[@]}" -shared -fPIC -o "$OUT/libqjs.so" "$OBJ"/*.o -lm -lpthread -Wl,--as-needed
  # a strip keeps the .so small; the .a keeps symbols for the AOT link step
  "$STRIPPER" --strip-unneeded "$OUT/libqjs.so" 2>/dev/null || true
  ls -la "$OUT"
done
