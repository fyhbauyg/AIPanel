# Qwen Image gateway backend

These files are derived from **dsh-qwen-studio 3.1.3** (`dsh-qwen` remote protocol)
and are distributed under the Apache License 2.0 in this directory.

- `qwen_gateway.py`
- `qwen_workflow.py`

Modifications in this repository:

- optional `model_id` from `gateway-config.json`
- optional quality/Turbo UNet, CLIP, VAE, and ControlNet file overrides
- `model` added to `/qwen/health`

The `dsh-qwen` v1 endpoints, required features, schedulers, and response
contract are unchanged.

Deployment example:

```text
C:\AI\CreativeModels\
  qwen_gateway.py
  qwen_workflow.py
  gateway-config.json
  ComfyUI\
  venv\
```

Create `gateway-config.json` from `../config/gateway-config.example.json` and
replace the placeholder API key with a random string of at least 16 characters.

See `LICENSE`, `NOTICE`, and `LICENSES/` for upstream attribution and licenses.
