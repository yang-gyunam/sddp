# Whisper CPU image

Start this service from the installation root. Compose builds the image locally.

```sh
docker compose up -d --wait sddp-whisper
curl -fsS -X POST http://localhost:9020/v1/models/Systran/faster-whisper-small
```

The model preparation request can take several minutes on the first start. In the Free
package and development checkout, `make whisper-warmup` also sends a test transcription.

The image provides local speech transcription. It listens on port 8000 and uses
`/home/ubuntu/.cache/huggingface/hub` for the model and Xet working cache. The default model
downloads about 460 MB. In a cold download, the model and Xet cache together used about 1 GiB.
An existing `whisper_data` volume can be reused.

`inputs.lock.json` pins the source archives and the Python wheels for each architecture.
`os/` lists the full APT package inventory of the runtime and build stages with the audited
minimum version of each package. Ubuntu keeps only the latest update of a package in its
indexes, and the ARM64 ports archive has no snapshot service, so exact versions would stop
being installable after the next security update. The build installs current versions, rejects
any package set that differs from the lock and any version older than the lock, and lists
the packages that are newer. Refresh the lock and repeat the audit when that list matters for a
release. The build verifies each downloaded source and wheel against its SHA-256 and compiles
without network access. APT uses the Ubuntu distribution's signed indexes.

The runtime includes the Speaches MIT and FFmpeg LGPL texts under `/usr/share/licenses`.
Python wheel notices are installed alongside their packages. Ubuntu package notices are
under `/usr/share/doc`. The AMD64 build adds the CTranslate2, spdlog and cpu_features notices.
The upstream source revisions and artifact URLs are recorded in the input lock.
