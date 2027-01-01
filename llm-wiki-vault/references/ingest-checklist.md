# Ingest Checklist

Use this checklist whenever ingesting a new source into the LLM Wiki.

## Before writing
- confirm the source path
- identify whether it is a standard, meeting note, report, article, or scratch note
- check whether a matching `来源摘要` page already exists
- check which existing `概念` / `标准` / `专题` pages are likely affected

## Write phase
- read the source first
- create or update the `来源摘要`
- update downstream synthesis pages
- add cross-links between impacted pages
- update `LLM Wiki/index.md`
- append a concise record to `LLM Wiki/log.md`

## Quality check
- no duplicate page created by naming drift
- no important contradiction hidden
- no new orphan page left unlinked
- any reusable conclusion promoted beyond the source summary layer
