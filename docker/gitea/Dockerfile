FROM gitea/gitea:28.4.0@sha256:aa90e8f00b755b0d665214ab9c14447ea44d3190dbe6b6d0cb46cd9c4f55d309

RUN apk add --no-cache --upgrade libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 libxml2=2.13.9-r5
# Gitea uses its built-in SQLite driver. GnuPG still needs sqlite-libs.
RUN apk del sqlite && ! command -v sqlite3
COPY licenses/OpenSSL-3.5.10.txt /usr/share/licenses/openssl/LICENSE.txt
COPY licenses/libxml2-2.13.9.txt /usr/share/licenses/libxml2/LICENSE.txt
