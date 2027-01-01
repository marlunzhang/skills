# Workflows

## Single Image

If the prompt is detailed, call `generate_image` directly. If it is brief, call `enhance_prompt`, show the enhanced prompt, and wait for confirmation.

## Multiple Directions

For 2+ images:

1. Propose 2-4 distinct directions.
2. Ask which to generate, including an "all" option.
3. Generate selected directions only.
4. Present exact URLs and saved paths.

Do not generate more than 4 images in one batch. For ComfyUI, generate one at a time.

## Product Photoshoot

Requires a product reference image. Plan exactly four directions:

1. Lifestyle Scene: natural use-context, soft daylight, 4:3 or 16:9.
2. Macro Detail: texture/material close-up, studio side light, 1:1.
3. Scale / Context: comparison object or pedestal, catalog lighting, 4:3.
4. Marketing Layout: negative space for headline, bold background, 3:4 or 9:16.

Pass the reference image in `referenceImages`; do not re-describe the original image in detail.

## Social Thumbnail

Use for short-video covers, mobile feed posters, and vertical thumbnails.

- Pass `aspectRatio: "9:16"`.
- Keep one focal point.
- Reserve top or bottom third for headline overlay.
- Prefer high contrast and bold saturated colors.
- Generate 2-3 genuinely different variants after confirmation.

## Reference Image Editing

For image edits, use a short prompt that only describes the change:

```json
{
  "prompt": "Add the text 'meigen.ai' at the bottom",
  "referenceImages": ["/absolute/path/to/source.png"]
}
```

## Video

Always confirm before running `generate_video`.

- `model` is required.
- Text-to-video: pass `prompt`, `model`, optional `duration`, `resolution`, `aspectRatio`, `tier`.
- Image-to-video: pass `firstFrame`; optionally `lastFrame`.
- Do not run videos in parallel.
