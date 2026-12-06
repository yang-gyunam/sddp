FROM redis:7.4.12-alpine@sha256:7f7d30b7fdd09467bac58198a1f166dd69789d348d4fe859cccb20e0cf287fbe

RUN apk add --no-cache --upgrade \
    busybox=1.37.0-r21 busybox-binsh=1.37.0-r21 ssl_client=1.37.0-r21 \
    libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 zlib=1.4-r0
COPY licenses/BusyBox-1.37.0.txt /usr/share/licenses/busybox/LICENSE.txt
COPY licenses/OpenSSL-3.5.10.txt /usr/share/licenses/openssl/LICENSE.txt
COPY licenses/Redis-7.4.12.txt /usr/share/licenses/redis/LICENSE.txt
COPY licenses/zlib-1.4.txt /usr/share/licenses/zlib/LICENSE.txt
