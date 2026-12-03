# SPDX-License-Identifier: Apache-2.0
"""Expose the Whisper routes used by SDDP with the existing Speaches model registry."""
from fastapi import FastAPI, HTTPException, Response
from huggingface_hub import try_to_load_from_cache

from speaches.dependencies import ApiKeyDependency, get_config
from speaches.executors.whisper.utils import model_registry
from speaches.hf_utils import delete_local_model_repo
from speaches.logger import setup_logger
from speaches.model_aliases import ModelId
from speaches.routers.stt import router as transcriptions


def model_is_cached(model_id):
    required_files = ("model.bin", "config.json", "tokenizer.json", "README.md")
    return all(isinstance(try_to_load_from_cache(model_id, name), str) for name in required_files)


def create_app():
    config = get_config()
    setup_logger(config.log_level)
    dependencies = [ApiKeyDependency] if config.api_key is not None else []
    app = FastAPI(title="SDDP Whisper", dependencies=dependencies)
    app.include_router(transcriptions)

    @app.get("/health")
    def health():
        return Response("OK", media_type="text/plain")

    @app.get("/v1/models")
    def list_models():
        return {"object": "list", "data": list(model_registry.list_local_models())}

    @app.get("/v1/models/{model_id:path}")
    def find_model(model_id: ModelId):
        for model in model_registry.list_local_models():
            if model.id == model_id:
                return model
        raise HTTPException(404, f"Model '{model_id}' not found")

    @app.post("/v1/models/{model_id:path}")
    def prepare_model(model_id: ModelId):
        if not any(model.id == model_id for model in model_registry.list_local_models()):
            if not any(model.id == model_id for model in model_registry.list_remote_models()):
                raise HTTPException(404, f"Model '{model_id}' not found")
        if model_is_cached(model_id):
            return Response(status_code=201)
        model_registry.download_model_files(model_id)
        if not model_is_cached(model_id):
            raise HTTPException(502, "The model download did not populate the required files")
        return Response(status_code=200)

    @app.delete("/v1/models/{model_id:path}")
    def delete_model(model_id: ModelId):
        try:
            delete_local_model_repo(model_id)
        except FileNotFoundError as error:
            raise HTTPException(404, error.args[0]) from error
        return {"detail": f"Model '{model_id}' deleted"}

    return app
