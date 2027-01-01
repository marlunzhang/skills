---
name: llm-wiki-vault
description: Maintain an Obsidian-style LLM Wiki inside an existing knowledge vault. Use when the user wants to build, extend, ingest into, lint, or query a persistent wiki layer over raw Markdown sources such as P.A.R.A, meeting notes, standards, clipped articles, and source summaries.
---

# LLM Wiki Vault

Build and maintain a persistent markdown wiki inside an existing knowledge vault.
This skill is for the pattern described by Karpathy's LLM Wiki idea: raw sources stay in place, while the LLM incrementally writes and updates a structured wiki layer.

## When to use this skill

Use this skill when the user wants to:
- create an `LLM Wiki/` layer in an existing Obsidian or markdown vault
- ingest one or more raw notes, standards, reports, or clipped articles into the wiki
- answer a question from the wiki and write the result back as a reusable page
- lint the wiki for stale claims, weak links, duplicate pages, or missing synthesis
- define or refine the schema that governs how the wiki is maintained

Do not use this skill for generic note taking with no persistent wiki intent.

## Core model

Treat the vault as three layers:
- **Raw sources**: existing folders such as `P.A.R.A/`, inbox notes, meeting notes, clipped markdown, OCR output, images
- **Wiki**: `LLM Wiki/` pages written and maintained by the LLM
- **Schema**: repository rules such as `AGENTS.md` plus `LLM Wiki/概览/Wiki Schema.md`

The raw layer is source-of-truth input. The wiki layer is the compounding synthesis layer. The schema layer constrains maintenance behavior.

## Default directory layout

If the user does not already have a wiki layer, create:
- `LLM Wiki/index.md`
- `LLM Wiki/log.md`
- `LLM Wiki/概览/`
- `LLM Wiki/概念/`
- `LLM Wiki/标准/`
- `LLM Wiki/专题/`
- `LLM Wiki/来源摘要/`

If the user already has an LLM Wiki, extend the existing structure instead of rebuilding it.

## Page roles

- **概览**: entry pages, workflow, methodology, navigation
- **概念**: stable concepts that accumulate over time
- **标准**: standard, policy, or guidance pages
- **专题**: synthesized pages organized by problem, domain, or task
- **来源摘要**: one page per raw source with extracted points and downstream impact

Avoid time-bucket containers as the organizing principle for the wiki.

## Workflow decision tree

### A. User wants to initialize a wiki in a vault
1. Inspect the vault root and existing structure.
2. Check for any existing `AGENTS.md`, `CLAUDE.md`, or wiki-like folders.
3. Create the default `LLM Wiki/` structure if absent.
4. Write or update schema instructions:
   - vault root `AGENTS.md` if appropriate for the environment
   - `LLM Wiki/概览/Wiki Schema.md`
   - `LLM Wiki/概览/Wiki 工作流.md`
5. Create `LLM Wiki/index.md` and `LLM Wiki/log.md`.
6. Seed a few starter pages from representative raw sources.

### B. User wants to ingest one or more sources
1. Identify the raw source paths.
2. Read the source material first; do not overwrite the source.
3. Create or update a page under `来源摘要/` named `来源摘要-原文件名`.
4. Update affected `概念` / `标准` / `专题` pages.
5. Add or update links in `LLM Wiki/index.md`.
6. Append an operation record to `LLM Wiki/log.md`.

### C. User asks a question against the wiki
1. Read `LLM Wiki/index.md` first.
2. Read the most relevant `概念`, `标准`, `专题`, and `来源摘要` pages.
3. Synthesize the answer.
4. If the answer creates reusable knowledge, write it back into the wiki as a new or updated `专题` or `概念` page.

### D. User wants maintenance or linting
Check for:
- orphan pages with weak inbound linking
- duplicate concept pages
- stale claims superseded by newer sources
- raw sources that never propagated into synthesis pages
- overgrown pages that should be split
- important concepts mentioned repeatedly but lacking their own page

## Operating rules

- Prefer updating existing pages over creating near-duplicates.
- Use double-bracket links such as `[[页面名]]` generously.
- Keep raw sources readable and largely immutable.
- When new evidence contradicts old synthesis, record it explicitly as an update or unresolved tension.
- Favor concept-based organization over date-based organization.
- Keep page names human-readable. Use dates only when the page itself is a source summary.
- Prefer Chinese output if the vault is primarily Chinese, but preserve important English names and standard numbers.

## Sensible defaults for page structure

For `来源摘要` pages, use:
- source path
- content type
- key points
- impacted pages
- current value
- open questions

For `概念` pages, use:
- concept
- why it matters
- current anchors in the vault
- relation to other concepts
- current judgment
- to be expanded

For `标准` pages, use:
- basic info
- why it matters in this vault
- currently confirmed structure
- current takeaways
- related sources
- to be expanded

For `专题` pages, use:
- topic conclusion
- main evidence
- practical scenarios
- opportunity / risk / next questions

## References

Load `references/llm-wiki-schema-template.md` when you need a starter schema for a vault.
Load `references/ingest-checklist.md` when performing repeated ingest work.
Load `references/page-templates.md` when creating many pages consistently.

## Output expectations

When initializing a vault, report:
- where the wiki was created
- which files were added or updated
- which starter pages were seeded
- how future sessions should trigger this skill

When ingesting sources, report:
- which raw source pages were read
- which wiki pages were created or updated
- what new synthesis was added

When linting, report:
- the top issues only
- concrete file targets for cleanup
- whether the wiki schema itself should change
