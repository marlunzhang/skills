# Automatic Image Model Selection

Use this guide for image requests sent through the OpenAI-compatible provider configured for this skill. The descriptions are routing heuristics for the two available local model IDs; they are not a reason to override an explicit model choice from the user.

## Model fit

| Model | Prefer when the primary result is | Strong cues in the request |
| --- | --- | --- |
| `group/gpt-image-2.6-flare` | A realistic scene or image with believable people, products, materials, space, and light | 写实、摄影、实拍、电影感、人像、时尚、产品摄影、生活方式、建筑、室内、风景、食物、材质、纹理、景深、自然光、柔和渐变、真实阴影 |
| `group/gpt-image-2.6-sunburst` | A designed visual whose value is illustration, graphic structure, typography, or a strong color and shape system | 插画、漫画、概念图、海报、封面、Logo、图标、品牌视觉、包装、信息图、流程图、UI 视觉、文字排版、几何图形、扁平形状、粗线条、高饱和、强对比、霓虹色块 |

Treat the table as a visual-intent router. For example, a product photo with natural reflections belongs to `flare`; a product advertisement that needs a headline, badge, and deliberate poster layout belongs to `sunburst`.

## Selection procedure

1. If the user names a model, use that model exactly and skip automatic routing.
2. Identify the primary deliverable rather than counting isolated keywords. A realistic subject inside a designed poster is `sunburst` when layout or typography is the main deliverable; a clean product shot with no designed text is `flare`.
3. For reference-image edits, classify the requested final treatment. Keep `flare` when the edit preserves photographic realism; choose `sunburst` when the requested change adds illustration, graphic shapes, typography, or a poster-like composition.
4. Choose `group/gpt-image-2.6-flare` for realistic/cinematic/photographic intent and `group/gpt-image-2.6-sunburst` for graphic/illustrative/layout-heavy intent.
5. For an ambiguous request where neither direction is clearly dominant, choose `group/gpt-image-2.6-flare` as the general-purpose fallback because it is the configured default.
6. For an OpenAI-compatible request, include only the selected `model` in the `generate_image` JSON and let the configured provider remain automatic. Do not call `list_models` for every request.
7. If the selected model is rejected by the endpoint, report the provider error instead of silently retrying with the other model; a retry could create a second billable generation and would hide a routing or access problem.

## Examples

- “写实的 SOC 指挥中心，冷色灯光，真实屏幕反光” → `group/gpt-image-2.6-flare`
- “赛博安全主题宣传海报，标题留出清晰排版区域，霓虹几何元素” → `group/gpt-image-2.6-sunburst`
- “白底高端耳机产品摄影，金属和皮革材质清晰可见” → `group/gpt-image-2.6-flare`
- “扁平化 DevSecOps Logo，盾牌、锁和信号绿图形，适合应用图标” → `group/gpt-image-2.6-sunburst`
