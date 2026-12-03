#!/bin/sh
# SPDX-License-Identifier: Apache-2.0
set -eu
arch=$1
export PKG_CONFIG_PATH=/opt/ffmpeg/lib/pkgconfig
export LD_LIBRARY_PATH=/opt/ffmpeg/lib:/out/ct2/lib
jobs=4
mkdir -p /out/python /out/licenses/ffmpeg /out/ct2/lib /build/wheels /build/tools

# The compiler stages only consume locally acquired, hash-verified inputs.
python3 -m pip install --disable-pip-version-check --no-index --no-deps --no-compile --target /build/tools \
  /inputs/build/*.whl /inputs/runtime/setuptools-*.whl
export PYTHONPATH=/build/tools
(
  cd /inputs/ffmpeg
  case "$arch" in
    amd64) set -- --disable-x86asm ;;
    arm64) set -- ;;
    *) echo "Unsupported architecture: $arch" >&2; exit 2 ;;
  esac
  ./configure --prefix=/opt/ffmpeg --enable-shared --disable-static --disable-programs \
    --disable-doc --disable-autodetect --disable-network --disable-everything "$@" \
    --enable-demuxer=wav,mov,matroska,ogg,mp3,aac,flac \
    --enable-decoder=aac,opus,vorbis,mp3,pcm_s16le,pcm_s24le,pcm_f32le,flac \
    --enable-parser=aac,opus,mpegaudio,vorbis,flac --enable-protocol=file,pipe --enable-filter=aresample,aformat
  make -j"$jobs"
  make install
  install -m 0644 COPYING.LGPLv2.1 /out/licenses/ffmpeg/LICENSE
)
python3 -m pip wheel --disable-pip-version-check --no-index --no-build-isolation --no-deps \
  --wheel-dir /build/wheels /inputs/pyav

if [ "$arch" = amd64 ]; then
  cmake -G Ninja -S /inputs/ctranslate2 -B /build/ct2 -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_INSTALL_PREFIX=/build/ct2-install -DCMAKE_INSTALL_LIBDIR=lib -DBUILD_CLI=OFF -DBUILD_TESTS=OFF \
    -DWITH_CUDA=OFF -DWITH_CUDNN=OFF -DWITH_MKL=OFF -DWITH_OPENBLAS=ON -DOPENMP_RUNTIME=COMP
  cmake --build /build/ct2 --parallel "$jobs"
  cmake --install /build/ct2
  (
    cd /inputs/ctranslate2/python
    CTRANSLATE2_ROOT=/build/ct2-install CMAKE_BUILD_PARALLEL_LEVEL="$jobs" python3 setup.py bdist_wheel -d /build/wheels
  )
  mkdir -p /out/ct2/lib /out/licenses/ctranslate2
  cp -a /build/ct2-install/lib/libctranslate2.so.4* /out/ct2/lib/
  install -m 0644 /inputs/ctranslate2/LICENSE /out/licenses/ctranslate2/LICENSE
  install -m 0644 /inputs/ctranslate2/third_party/spdlog/LICENSE /out/licenses/ctranslate2/spdlog-LICENSE
  install -m 0644 /inputs/ctranslate2/third_party/cpu_features/LICENSE /out/licenses/ctranslate2/cpu_features-LICENSE
fi

python3 -m pip install --disable-pip-version-check --no-index --no-deps --no-compile --target /out/python \
  /inputs/runtime/*.whl /build/wheels/*.whl
python3 /recipe/prepare.py stage-speaches /inputs/speaches /out
