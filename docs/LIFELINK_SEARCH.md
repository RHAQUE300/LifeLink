# LifeLink Search

LifeLink Search is a first-party LifeLink app tile backed by an independent, domain-scoped public web index. It does not proxy Google or Bing and does not claim complete-web coverage. It starts with a small curated public-interest source collection plus domains deliberately contributed by users, crawls same-host links, respects robots.txt and builds its own index.

## Components
- search.html: standalone LifeLink app opened in the existing WebView2 workspace.
- lifelink-search-worker.js: crawler, safe URL handling, FTS query builder, authenticated API and AI answer orchestration.
- migrations/0001_lifelink_search.sql: Cloudflare D1 schema and FTS5 index.
- cloudflare-worker.js: independent /api/search routes; the previous Gemini-powered endpoint is removed.
- AI answers use the existing OpenRouter free-model route only. Basic indexed search works without an AI key.

## Free Cloudflare setup
1. Create a D1 database named lifelink-search in the account hosting the LifeLink API Worker.
2. Apply: wrangler d1 migrations apply lifelink-search --remote.
3. Add a D1 binding named LIFELINK_SEARCH_DB to the existing lifelink-api Worker.
4. Add a Cron Trigger every 15 minutes. Each run processes at most five pages.
5. Deploy cloudflare-worker.js and lifelink-search-worker.js.
6. Sign into LifeLink and open the Search tile. Until the binding and migration exist, Search shows a setup-required state rather than falling back to third-party or paid search.

The repository intentionally does not add a wrangler.toml because the existing Worker is dashboard-managed and a guessed config could overwrite its production bindings.

The migration includes a starter collection (MDN, Python documentation, NASA, NIST, WHO, NOAA, the Library of Congress and the UN). The scheduled crawler gradually processes these sources; robots.txt and availability may limit individual domains. The crawler refreshes only the seed page for a source after seven days; it does not reset every already-indexed child page during a refresh.

## Crawl policy
Only public HTTP(S) HTML pages on a hostname explicitly contributed in the app are eligible. Crawling stays on that host, rejects cross-host redirects, follows robots.txt, rejects IP literals and local/internal hostnames, limits response size, link count, depth and pages per scheduled run, and backs off failed URLs. No Vault, browser history, cookies, credentials or private app content is indexed. Source submissions contribute to a shared index and may become searchable by other LifeLink users.

## Honest coverage limits
This is a real independent crawler/index foundation, not a Google-scale index. Initial coverage is limited to contributed domains. It does not yet ingest Common Crawl archives, crawl the whole web, index binary documents or provide image/video search. Those require separate scale-out work and resource/policy review.

Run node tests/lifelink-search.test.mjs and the existing full LifeLink JavaScript workflow.