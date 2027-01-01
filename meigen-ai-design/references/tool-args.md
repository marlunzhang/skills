# Tool Arguments

All commands use this shape, run from the skill root directory:

```bash
node scripts/meigen_tool_runner.cjs <tool> '<json>'
```

Add `--json` to print the raw structured result JSON. Without `--json`, the script prints the text result.

## Free Tools

`search_gallery`

```json
{
  "query": "cyberpunk portrait",
  "category": "Photography",
  "limit": 5,
  "offset": 0,
  "sortBy": "rank"
}
```

Categories: `Photography`, `Illustration & 3D`, `Product & Brand`, `Food & Drink`, `Poster Design`, `UI & Graphic`.

`get_inspiration`

```json
{ "imageId": "2041000388133106148" }
```

`enhance_prompt`

```json
{ "prompt": "a cat in space", "style": "realistic" }
```

Styles: `realistic`, `anime`, `illustration`.

`list_models`

```json
{ "activeOnly": true }
```

`manage_preferences`

```json
{ "action": "get" }
```

```json
{
  "action": "set",
  "style": "realistic",
  "aspectRatio": "auto",
  "model": "group/gpt-image-2.6-flare",
  "provider": "openai",
  "styleNotes": "clean editorial lighting"
}
```

Actions: `get`, `set`, `add_favorite`, `remove_favorite`.

## Script Commands

`doctor`

```bash
node scripts/meigen_tool_runner.cjs doctor
```

`configure_openai`

```bash
node scripts/meigen_tool_runner.cjs configure_openai '{"openaiBaseUrl":"https://your-endpoint.example/v1","openaiModel":"group/gpt-image-2.6-flare"}'
```

JSON form:

```json
{
  "openaiBaseUrl": "https://your-endpoint.example/v1",
  "openaiModel": "group/gpt-image-2.6-flare",
  "openaiApiKey": "sk-..."
}
```

Do not include `openaiApiKey` unless the user explicitly wants the skill to store it in `~/.config/meigen-skill/config.json`.

## Generation

`generate_image`

```json
{
  "prompt": "minimal SOC team logo, black and signal green",
  "aspectRatio": "1:1",
  "resolution": "1K",
  "quality": "medium",
  "referenceImages": ["/absolute/path/to/logo-ref.png"]
}
```

Optional fields: `model`, `size`, `aspectRatio`, `resolution`, `quality`, `referenceImages`, `provider`, `workflow`, `negativePrompt`.

For OpenAI-compatible image generation, read `model-selection.md` and pass the selected `group/gpt-image-2.6-flare` or `group/gpt-image-2.6-sunburst` in `model`. An explicit user choice takes precedence.

Use `size` mainly for OpenAI-compatible providers, for example `1024x1024`, `1536x1024`, or `auto`. Use `aspectRatio` for MeiGen and workflow-based generation.

Use absolute paths for local files (on Windows, JSON paths need escaped backslashes, for example `C:\\path\\to\\logo-ref.png`).

`generate_video`

```json
{
  "prompt": "slow cinematic push-in on a futuristic SOC command center",
  "model": "seedance-2-0",
  "tier": "fast",
  "duration": 5,
  "resolution": "720p",
  "aspectRatio": "16:9"
}
```

Optional first/last frame:

```json
{
  "prompt": "animate this product photo with a slow luxury reveal",
  "model": "seedance-2-0",
  "duration": 5,
  "firstFrame": "/absolute/path/to/product.png"
}
```

`comfyui_workflow`

```json
{ "action": "list" }
```

```json
{ "action": "import", "name": "txt2img", "filePath": "/absolute/path/to/txt2img.json" }
```

```json
{ "action": "modify", "name": "txt2img", "nodeId": "12", "input": "steps", "value": "30" }
```

Actions: `list`, `view`, `import`, `modify`, `delete`.
