FROM --platform=$BUILDPLATFORM golang:1.27.4-alpine@sha256:70bd7ddea8b6cbe5d6943cde279d6b67feb10cc924fb9100d1d8757c1575b280 AS gosu-build
ARG TARGETOS TARGETARCH
ADD --checksum=sha256:207a2045e890d3ca3326027c5f585733085960b401a49dbc00e3bb628c054cf8 https://codeload.github.com/tianon/gosu/tar.gz/refs/tags/1.20 /tmp/gosu.tar.gz
RUN mkdir /src && tar -xzf /tmp/gosu.tar.gz --strip-components=1 -C /src
WORKDIR /src
RUN --mount=type=tmpfs,target=/tmp --mount=type=tmpfs,target=/go/pkg/mod \
    GOCACHE=/tmp/go-cache GOTOOLCHAIN=local CGO_ENABLED=0 GOOS="$TARGETOS" GOARCH="$TARGETARCH" go build -mod=readonly -trimpath -o /out/gosu . \
    && install -m 0644 -D LICENSE /out/licenses/gosu/LICENSE \
    && install -m 0644 -D "$(go env GOMODCACHE)/github.com/moby/sys/user@v0.4.1/LICENSE" /out/licenses/gosu/moby-sys-user-LICENSE \
    && install -m 0644 -D "$(go env GOMODCACHE)/golang.org/x/sys@v0.1.0/LICENSE" /out/licenses/gosu/go-x-sys-LICENSE \
    && install -m 0644 -D "$(go env GOROOT)/LICENSE" /out/licenses/gosu/Go-LICENSE \
    && install -m 0644 -D "$(go env GOROOT)/PATENTS" /out/licenses/gosu/Go-PATENTS

# Ubuntu 24.04 ships glibc and libxml2 security fixes that Debian Bookworm does not.
# The rest of this file reproduces the official postgres:16 image contract that
# Compose, high availability and the recovery tools rely on.
FROM ubuntu:24.04@sha256:562111b88caa79c71391c0c4d3c2114a7d5c35915c20561fd893cb1e07929e6b
ENV PG_MAJOR=16 \
    PG_VERSION=16.16-1.pgdg24.04+1 \
    PGVECTOR_VERSION=0.8.7-2.pgdg24.04+1 \
    GOSU_VERSION=1.20 \
    LANG=en_US.utf8 \
    PGDATA=/var/lib/postgresql/data \
    PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/usr/lib/postgresql/16/bin

# Same IDs as the official image, created before any package can claim them, so
# existing volumes and archives restored with --numeric-owner keep their owner.
RUN set -eux; \
    groupadd --system --gid 999 postgres; \
    useradd --system --gid postgres --uid 999 --home-dir /var/lib/postgresql --no-log-init --shell /bin/bash postgres; \
    install -d -o postgres -g postgres -m 1777 /var/lib/postgresql

COPY pgdg.asc /usr/share/keyrings/postgresql-pgdg.asc
RUN --mount=type=tmpfs,target=/var/lib/apt/lists --mount=type=tmpfs,target=/var/cache/apt set -eux; \
    echo '0144068502a1eddd2a0280ede10ef607d1ec592ce819940991203941564e8e76  /usr/share/keyrings/postgresql-pgdg.asc' | sha256sum -c -; \
    apt-get update; \
    DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      ca-certificates locales libnss-wrapper xz-utils zstd postgresql-common; \
    localedef -i en_US -c -f UTF-8 -A /usr/share/locale/locale.alias en_US.UTF-8; \
    locale -a | grep -qx 'en_US.utf8'; \
    sed -ri 's/^#?[[:space:]]*(create_main_cluster)[[:space:]]*=.*$/\1 = false/' /etc/postgresql-common/createcluster.conf; \
    grep -qx 'create_main_cluster = false' /etc/postgresql-common/createcluster.conf; \
    echo 'deb [signed-by=/usr/share/keyrings/postgresql-pgdg.asc] https://apt.postgresql.org/pub/repos/apt noble-pgdg main' \
      > /etc/apt/sources.list.d/pgdg.list; \
    apt-get update; \
    DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
      libc6 libxml2 "postgresql-$PG_MAJOR=$PG_VERSION" "postgresql-client-$PG_MAJOR=$PG_VERSION" \
      "postgresql-$PG_MAJOR-pgvector=$PGVECTOR_VERSION"; \
    dpkg --compare-versions "$(dpkg-query -W -f '${Version}' libc6)" ge 2.39-0ubuntu8.8; \
    dpkg --compare-versions "$(dpkg-query -W -f '${Version}' libxml2)" ge 2.9.14+dfsg-1.3ubuntu3.8; \
    test -z "$(ls -A /etc/postgresql)"; \
    postgres --version

RUN set -eux; \
    dpkg-divert --add --rename --divert /usr/share/postgresql/postgresql.conf.sample.dpkg "/usr/share/postgresql/$PG_MAJOR/postgresql.conf.sample"; \
    cp -v /usr/share/postgresql/postgresql.conf.sample.dpkg /usr/share/postgresql/postgresql.conf.sample; \
    ln -sv ../postgresql.conf.sample "/usr/share/postgresql/$PG_MAJOR/"; \
    sed -ri "s!^#?(listen_addresses)\s*=\s*\S+.*!\1 = '*'!" /usr/share/postgresql/postgresql.conf.sample; \
    grep -F "listen_addresses = '*'" /usr/share/postgresql/postgresql.conf.sample; \
    install -d -o postgres -g postgres -m 3777 /var/run/postgresql; \
    install -d -o postgres -g postgres -m 1777 "$PGDATA"; \
    mkdir /docker-entrypoint-initdb.d

# The official entrypoint at the commit whose files match the Bookworm image this replaces.
ADD --chmod=0755 --checksum=sha256:9c440299ae04a0a79d55b8bf03307036d890a40979d2fb698073c9050d4b20a5 \
    https://raw.githubusercontent.com/docker-library/postgres/4f9ced003ba58a854656ba150d146243d27ae3ac/16/bookworm/docker-entrypoint.sh \
    /usr/local/bin/docker-entrypoint.sh
ADD --chmod=0755 --checksum=sha256:922ade6b23a312e65023349b36e873752b15ff38ae4c0ae461d74451e104f312 \
    https://raw.githubusercontent.com/docker-library/postgres/4f9ced003ba58a854656ba150d146243d27ae3ac/16/bookworm/docker-ensure-initdb.sh \
    /usr/local/bin/docker-ensure-initdb.sh
ADD --chmod=0644 --checksum=sha256:87ffd2c45e3f90cfa3407b5c40ef8333e87c3e875e4895f8b64df758198deafc \
    https://raw.githubusercontent.com/docker-library/postgres/4f9ced003ba58a854656ba150d146243d27ae3ac/LICENSE \
    /usr/share/licenses/docker-library-postgres/LICENSE
RUN ln -sT docker-ensure-initdb.sh /usr/local/bin/docker-enforce-initdb.sh
# Refuse data directories that a different C library created (see postgres-guard.sh).
RUN install -d -m 0755 /usr/share/sddp && echo ubuntu-24.04 > /usr/share/sddp/postgres-base
COPY --chmod=0755 postgres-guard.sh /usr/local/bin/postgres
COPY --chmod=0755 initdb-record-base.sh /usr/local/bin/initdb
COPY --from=gosu-build /out/gosu /usr/local/bin/gosu
COPY --from=gosu-build /out/licenses/gosu/ /usr/share/licenses/gosu/

VOLUME /var/lib/postgresql/data
ENTRYPOINT ["docker-entrypoint.sh"]
STOPSIGNAL SIGINT
EXPOSE 5432
CMD ["postgres"]
