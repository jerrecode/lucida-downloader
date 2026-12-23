#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p dist/cache
if test -d Packaging/sources; then cp Packaging/sources/{lame.tar.gz,ffmpeg.tar.xz} dist/cache/; fi
test -f dist/cache/ffmpeg.tar.xz || curl -fsSL --retry 2 https://ffmpeg.org/releases/ffmpeg-8.1.4.tar.xz -o dist/cache/ffmpeg.tar.xz
test -f dist/cache/lame.tar.gz || curl -fsSL --retry 2 https://deb.debian.org/debian/pool/main/l/lame/lame_3.100.orig.tar.gz -o dist/cache/lame.tar.gz
(cd dist/cache; sha256sum -c ../../Packaging/codecs.sha256)
base=$PWD
for os in ${1:-linux win};do
  dir="$base/dist/codecs/$os"
  prefix="$dir/local"
  host=();cross=();ext=""
  if [ "$os" = win ];then
    host=(--host=x86_64-w64-mingw32)
    cross=(--cross-prefix=x86_64-w64-mingw32- --enable-cross-compile --target-os=mingw32 --arch=x86_64 --extra-ldflags=-static)
    ext=.exe
  fi
  if test -f "$dir/ffmpeg$ext";then continue;fi
  mkdir -p "$dir"
  cd "$dir"
  tar xzf "$base/dist/cache/lame.tar.gz"
  cd lame-3.100
  CFLAGS="-O2 -fcommon" ./configure "${host[@]}" --prefix="$prefix" --disable-shared --enable-static --disable-frontend --disable-decoder --disable-gtktest
  make -j4 && make install
  cd "$dir"; tar xJf "$base/dist/cache/ffmpeg.tar.xz"
  cd ffmpeg-8.1.4
  ./configure "${cross[@]}" --disable-autodetect --disable-network --disable-doc --disable-debug --disable-everything --disable-ffplay --disable-ffprobe --disable-avdevice --disable-swscale --disable-x86asm --enable-ffmpeg --enable-libmp3lame --extra-cflags="-I$prefix/include" --extra-ldflags="-L$prefix/lib" --enable-protocol=file,pipe --enable-demuxer=mp3,flac,wav,mov,ogg,aiff,asf --enable-muxer=mp3,flac,wav,ipod --enable-parser=aac,flac,mpegaudio,opus,vorbis --enable-decoder=mp3float,mp3,flac,pcm_s16le,pcm_s24le,pcm_s32le,pcm_f32le,pcm_s16be,pcm_s24be,pcm_s32be,aac,alac,vorbis,opus,wmav1,wmav2 --enable-encoder=pcm_s16le,pcm_s24le,pcm_s32le,flac,aac,libmp3lame --enable-filter=aresample,aformat,anull,atrim
  make -j${JOBS:-4} ffmpeg$ext
  cp ffmpeg$ext "$dir/"
  cd "$base"
done
