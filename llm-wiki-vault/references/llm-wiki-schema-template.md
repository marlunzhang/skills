# LLM Wiki Schema Template

Use this as a starter when a vault does not yet have explicit wiki rules.
Adapt paths and language to the user's vault.

## Suggested root rule set

The vault keeps three layers:
- raw sources remain in their original folders and are treated as read-first, mostly immutable input
- `LLM Wiki/` is the persistent synthesis layer written by the LLM
- the schema layer lives in `AGENTS.md` and `LLM Wiki/概览/Wiki Schema.md`

## Suggested operating rules

1. Read `LLM Wiki/index.md` before answering from the wiki.
2. For every new source ingested:
   - keep the raw source in place
   - create or update a `来源摘要` page
   - update affected `概念` / `标准` / `专题`
   - update `LLM Wiki/index.md`
   - append to `LLM Wiki/log.md`
3. Prefer Chinese output if that matches the vault.
4. Use `[[double links]]` liberally.
5. Do not silently overwrite contradicted conclusions.
6. Prefer extending current categories before adding new ones.
7. Avoid time-bucket organization for synthesis pages.
