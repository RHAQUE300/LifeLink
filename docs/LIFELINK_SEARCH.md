# LifeLink Search

LifeLink Search is a first-party LifeLink app tile backed by an independent, domain-scoped public web index. It does not proxy Google or Bing and does not claim complete-web coverage. It starts with a small curated public-interest source collection plus domains deliberately contributed by users, crawls same-host links, respects robots.txt and builds its own index.

## LifeLink interface integration

Search is not a separate web page or a visual recreation of LifeLink. The Search tile navigates to the native `#/search` route in `index.html`. The existing application header, dock, AI / notifications / settings / account Islands, modal surfaces, typography, glass styles, colour scheme and user preferences remain the same live DOM and settings state as the rest of LifeLink. Changing Theme, Background, Glass blur, Glass opacity, Text size, Animations or Density in LifeLink Settings automatically changes the Search route because the existing `applyPrefs()` function applies those settings to the same document. Search reuses the existing authenticated Supabase client; it does not create a second login session.

## Components
- index.html#/search: native route inside the exact LifeLink single-page app shell. Search uses the same header, dock, Islands, global styles, controls and live `S.p` settings / `applyPrefs()` as every other LifeLink route.
- lifelink-search-ui.js: Search UI and API controller. It reuses LifeLink's existing Supabase client/session and calls the authenticated Search endpoints.
- search.html: compatibility redirect to `index.html#/search`; it does not contain a separate theme or UI.
- lifelink-search-worker.js: crawler, safe URL handling, FTS query builder, authenticated API and AI answer orchestration.
- migrations/0001_lifelink_search.sql: Cloudflare D1 schema and FTS5 index.
- cloudflare-worker.js: independent /api/search routes; the previous Gemini-powered endpoint is removed.
- AI answers use the existing OpenRouter free-model route only. Basic indexed search works without an AI key.

## Cloudflare setup and cost requirements

D1 is available on both Cloudflare Workers Free and Workers Paid plans, subject to each plan's D1 quotas. The crawler/API runtime is a separate cost consideration.

**Important: the existing `lifelink-api` Worker currently reports `usage_model: standard`. Cloudflare documents the Standard usage model as part of Workers Paid, which has a minimum account charge of US$5/month.** The connected Cloudflare session did not expose billing-read access, so the account's active subscription and spending limits could not be independently confirmed. No subscription was activated by this repository work. See the [official Workers pricing and limits](https://developers.cloudflare.com/workers/platform/pricing/).

The current crawler processes up to five pages per scheduled invocation. Workers Free allows 10 ms CPU per invocation, including Cron Triggers; the current batch crawler has not been verified to fit that limit. Do not describe the current production configuration as zero-cost or enable recurring crawling on a Free plan without redesigning and measuring the per-invocation CPU usage.

### Deployment steps (Workers Standard only, pending owner billing approval)
1. Use the existing D1 database named `lifelink-search` in the account hosting the LifeLink API Worker.
2. Apply: `wrangler d1 migrations apply lifelink-search --remote`.
3. Keep the D1 binding named `LIFELINK_SEARCH_DB` on `lifelink-api`.
4. Only after confirming the existing Workers Paid subscription is acceptable, configure the Cron Trigger (currently intended every 15 minutes; each run processes at most five pages).
5. Deploy `cloudflare-worker.js` and `lifelink-search-worker.js`.
6. Sign into LifeLink and open the Search tile. Until the binding and migration exist, Search shows a setup-required state rather than falling back to third-party or paid search.

The repository intentionally does not add a `wrangler.toml` because the existing Worker is dashboard-managed and a guessed config could overwrite its production bindings.

### Current production status (2027-01-02)
- D1 database and migration are present. A live D1 check on 2027-01-02 confirmed eight active seed sources, eight queued URLs, zero indexed pages and zero failed URLs.
- No pages have been indexed yet; no Cron Trigger is active.
- Worker version 64 contains the independent Search API and legacy LifeLink AI response compatibility.
- The Cron Trigger is intentionally disabled until the owner confirms the existing Workers Paid billing arrangement. No recurring crawler execution is active.

The migration includes a starter collection (MDN, Python documentation, NASA, NIST, WHO, NOAA, the Library of Congress and the UN). The crawler refreshes only the seed page for a source after seven days; it does not reset every already-indexed child page during a refresh.

## Crawl policy
Only public HTTP(S) HTML pages on a hostname explicitly contributed in the app are eligible. Crawling stays on that host, rejects cross-host redirects, follows robots.txt, rejects IP literals and local/internal hostnames, limits response size, link count, depth and pages per scheduled run, and backs off failed URLs. No Vault, browser history, cookies, credentials or private app content is indexed. Source submissions contribute to a shared index and may become searchable by other LifeLink users.

## Honest coverage limits
This is a real independent crawler/index foundation, not a Google-scale index. Initial coverage is limited to contributed domains. It does not yet ingest Common Crawl archives, crawl the whole web, index binary documents or provide image/video search. Those require separate scale-out work and resource/policy review.

Run `node tests/lifelink-search.test.mjs` and the existing full LifeLink JavaScript workflow. Search's API and full-text query remain independent of the shell; an empty index will honestly return no indexed results until the queued pages are crawled and indexed.