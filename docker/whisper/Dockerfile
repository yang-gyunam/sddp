# SPDX-License-Identifier: Apache-2.0
FROM ubuntu:24.04@sha256:562111b88caa79c71391c0c4d3c2114a7d5c35915c20561fd893cb1e07929e6b AS runtime
ARG TARGETARCH
COPY install-os.sh /tmp/install-os.sh
COPY os/runtime-${TARGETARCH}.lock /tmp/runtime.lock
RUN sh /tmp/install-os.sh /tmp/runtime.lock && rm /tmp/install-os.sh /tmp/runtime.lock

FROM runtime AS build
ARG TARGETARCH
COPY install-os.sh /tmp/install-os.sh
COPY os/build-${TARGETARCH}.lock /tmp/build.lock
RUN sh /tmp/install-os.sh /tmp/build.lock
COPY inputs.lock.json prepare.py build-runtime.sh /recipe/
RUN python3 /recipe/prepare.py download /recipe/inputs.lock.json "${TARGETARCH}" /inputs
RUN --network=none sh /recipe/build-runtime.sh "${TARGETARCH}"

FROM runtime
WORKDIR /home/ubuntu/speaches
ENV HOME=/home/ubuntu ENABLE_UI=false UVICORN_HOST=0.0.0.0 UVICORN_PORT=8000 \
    HF_HUB_DISABLE_TELEMETRY=1 DO_NOT_TRACK=1 DISABLE_TELEMETRY=1 PYTHONDONTWRITEBYTECODE=1 \
    LD_LIBRARY_PATH=/home/ubuntu/speaches/ct2/lib:/opt/ffmpeg/lib PYTHONPATH=/home/ubuntu/speaches/python \
    HF_XET_CACHE=/home/ubuntu/.cache/huggingface/hub/.xet WHISPER__INFERENCE_DEVICE=cpu OPENBLAS_NUM_THREADS=1
COPY --from=build /opt/ffmpeg/lib/ /opt/ffmpeg/lib/
COPY --from=build /out/licenses/ /usr/share/licenses/
COPY --from=build /out/python/ ./python/
COPY --from=build /out/ct2/ ./ct2/
COPY --from=build /out/model_aliases.json .
COPY app.py .
RUN install -d -o ubuntu -g ubuntu "$HOME/.cache/huggingface/hub"
USER ubuntu
EXPOSE 8000
CMD ["python3", "-m", "uvicorn", "--factory", "app:create_app"]
