# Providers

The skill invokes the official `meigen@1.3.2` npm package through `scripts/meigen_tool_runner.cjs`; no separate service needs to be started.

## Configuration Order

1. `MEIGEN_SKILL_*` environment variables
2. `~/.config/meigen-skill/config.json` (`%USERPROFILE%\.config\meigen-skill\config.json` on Windows)
3. Standard MeiGen/OpenAI environment variables (`MEIGEN_API_TOKEN`, `OPENAI_API_KEY`, `OPENAI_BASE_URL`, `OPENAI_MODEL`, `COMFYUI_URL`)
4. `~/.config/meigen/config.json`
5. Package defaults

Example config file:

```json
{
  "openaiApiKey": "sk-...",
  "openaiBaseUrl": "https://your-endpoint.example/v1",
  "openaiModel": "group/gpt-image-2.6-flare",
  "comfyuiUrl": "http://localhost:8188"
}
```

Write skill-specific OpenAI-compatible config (run from the skill root directory):

```bash
node scripts/meigen_tool_runner.cjs configure_openai '{"openaiBaseUrl":"https://your-endpoint.example/v1","openaiModel":"group/gpt-image-2.6-flare"}'
```

Keep the configured base URL in standard OpenAI form with `/v1`. The bundled runner adapts it for `meigen@1.3.2`, which appends `/v1/images/generations` to the base URL itself.

When automatic model routing is enabled, `openaiModel` is the fallback for ambiguous prompts. Read `model-selection.md` before choosing between `group/gpt-image-2.6-flare` and `group/gpt-image-2.6-sunburst`.

Skill-specific environment overrides:

- `MEIGEN_SKILL_OPENAI_API_KEY`
- `MEIGEN_SKILL_OPENAI_BASE_URL`
- `MEIGEN_SKILL_OPENAI_MODEL`
- `MEIGEN_SKILL_MEIGEN_API_TOKEN`
- `MEIGEN_SKILL_COMFYUI_URL`
- `MEIGEN_SKILL_OUTPUT_DIR`
- `MEIGEN_SKILL_VIDEO_OUTPUT_DIR`

## Provider Behavior

- MeiGen platform: selected when `MEIGEN_API_TOKEN` or `meigenApiToken` exists.
- ComfyUI: selected when workflows exist under `~/.config/meigen/workflows/`.
- OpenAI-compatible: selected when `OPENAI_API_KEY`, `MEIGEN_SKILL_OPENAI_API_KEY`, or `openaiApiKey` exists.

Default provider priority is MeiGen, then ComfyUI, then OpenAI-compatible.

At startup the runner checks whether an OpenAI-compatible base URL and API key are configured (environment variables or config files). If either is missing and neither a MeiGen token nor ComfyUI workflows are configured, it prints a reminder to stderr with setup instructions.

## Privacy

- ComfyUI keeps generation local, but reference handling depends on the workflow.
- MeiGen platform sends prompts/reference images to MeiGen services.
- OpenAI-compatible mode sends prompts/reference images to `OPENAI_BASE_URL`.
- Local reference images are compressed before upload for API providers. ComfyUI can use local paths directly.

## Troubleshooting

- No providers: set `MEIGEN_API_TOKEN`, OpenAI-compatible env vars, or configure ComfyUI workflows.
- Model not found: run `list_models`.
- ComfyUI unreachable: check `COMFYUI_URL` and `curl <url>/system_stats`.
- Reference image path not found: use an absolute path.
- Timeout: image generation can take tens of seconds; video can take several minutes.
