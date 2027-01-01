---
name: meigen-ai-design
description: Use when the user wants AI image or video generation, prompt enhancement, visual inspiration search, product photoshoots, social thumbnails, reference-image generation, or ComfyUI workflow management. For OpenAI-compatible image generation, automatically route each request between group/gpt-image-2.6-flare and group/gpt-image-2.6-sunburst according to the requested visual outcome.
---

# MeiGen AI Design

Execute image and video tasks through the bundled Node script from this skill's root directory:

```bash
node scripts/meigen_tool_runner.cjs <tool> '<json>'
```

Running the script requires Node.js 18+ and npm (used on first run). The first run installs `meigen@1.3.2` into a per-user cache directory: `%LOCALAPPDATA%\meigen-skill` on Windows, `~/Library/Caches/meigen-skill` on macOS, and `${XDG_CACHE_HOME:-~/.cache}/meigen-skill` on Linux. Set `MEIGEN_SKILL_CACHE_DIR` to override the cache location, or `MEIGEN_SKILL_PACKAGE_VERSION` only when a different package version is needed.

Skill-specific config lives at `~/.config/meigen-skill/config.json` (`%USERPROFILE%\.config\meigen-skill\config.json` on Windows) and overrides inherited process environment when a key is present. This prevents unrelated `OPENAI_BASE_URL` / `OPENAI_MODEL` values from hijacking image generation.

Every tool run first checks whether the OpenAI-compatible base URL and API key are configured. If either is missing and no other provider is configured, the runner prints a configuration reminder to stderr; relay it to the user and help configure before generating.

Shell notes for JSON arguments:

- In bash, zsh, and PowerShell, single-quoted JSON works as shown above.
- In Windows `cmd.exe`, wrap JSON in double quotes and escape inner quotes, or pass it through stdin.

## Tools

- `search_gallery`: search curated visual prompts; free.
- `get_inspiration`: fetch full prompt/images for a gallery entry; free.
- `enhance_prompt`: expand a brief idea into a better visual prompt; free.
- `list_models`: list current MeiGen model capabilities; free.
- `generate_image`: generate image through MeiGen, OpenAI-compatible API, or ComfyUI.
- `generate_video`: generate video through MeiGen platform.
- `comfyui_workflow`: import/list/view/modify/delete local ComfyUI workflows.
- `manage_preferences`: read/write style, aspect ratio, model, and favorite prompt preferences.
- `doctor`: script-level config check; not an upstream MeiGen tool.
- `configure_openai`: write skill-specific OpenAI-compatible base URL/model/key.

For exact argument schemas, read `references/tool-args.md`.

## Provider Setup

Provider selection, configuration precedence, environment variables, and privacy notes are documented in `references/providers.md`.

Check the local setup with:

```bash
node scripts/meigen_tool_runner.cjs doctor
```

To pin the OpenAI-compatible image endpoint for this skill, pass your endpoint URL and model:

```bash
node scripts/meigen_tool_runner.cjs configure_openai '{"openaiBaseUrl":"https://your-endpoint.example/v1","openaiModel":"group/gpt-image-2.6-flare"}'
```

Read `references/model-selection.md` only when generating through an OpenAI-compatible image provider. Read `references/workflows.md` when the user asks for product photos, social thumbnails, batch variants, reference-image generation, or video.

## Operating Rules

- Never describe generated images or videos as if you saw them. Relay only returned URLs and saved paths.
- For an OpenAI-compatible image provider, automatically choose `group/gpt-image-2.6-flare` or `group/gpt-image-2.6-sunburst` using `references/model-selection.md` and pass the selected `model` to `generate_image`. An explicit user model choice always wins.
- Do not pass either of these OpenAI model IDs to MeiGen or ComfyUI; use the model/workflow identifiers supported by the selected provider. Leave `provider` omitted unless the user explicitly chooses one.
- Confirm before generating multiple images, any video, or higher-than-default resolution.
- For brief prompts under about 30 words, use `enhance_prompt` first and wait for confirmation before generation.
- For edits with a reference image, keep the prompt short and literal; put the image path/URL in `referenceImages`, `firstFrame`, or `lastFrame`.
- For multiple directions, show a small plan first, then generate only selected directions.
- For ComfyUI, run one generation at a time.

## Examples

More argument schemas and examples are in `references/tool-args.md`.

```bash
node scripts/meigen_tool_runner.cjs search_gallery '{"query":"cyberpunk product photo","limit":4}'
node scripts/meigen_tool_runner.cjs generate_image '{"prompt":"minimal SOC team logo, sharp vector mark","aspectRatio":"1:1"}'
```
