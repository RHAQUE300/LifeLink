/* LifeLink Search UI — mounted inside the existing LifeLink app shell. */
(function (root) {
  'use strict';
  if (!root || !root.document) return;

  const API_FALLBACK = 'https://lifelink-api.ruhaque300.workers.dev';
  let mountedRoot = null;
  let activeSearch = 0;
  let searching = false;

  function getRoot() {
    return root.document.getElementById('lifelink-search-app');
  }

  function byId(id, scope) {
    return (scope || getRoot())?.querySelector('#' + id) || null;
  }

  function node(tag, className, value) {
    const item = root.document.createElement(tag);
    if (className) item.className = className;
    if (value !== undefined) item.textContent = String(value);
    return item;
  }

  function setStatus(message, error) {
    const status = byId('lks-status');
    if (!status) return;
    status.textContent = message;
    status.classList.toggle('is-error', !!error);
  }

  function setNote(message) {
    const note = byId('lks-index-note');
    if (note) note.textContent = message;
  }

  async function accessToken() {
    if (typeof ensureSupabaseClient !== 'function' || !(await ensureSupabaseClient())) {
      throw new Error('LifeLink sign-in is unavailable. Reload LifeLink and try again.');
    }
    const client = typeof supabaseClient !== 'undefined' ? supabaseClient : null;
    if (!client?.auth?.getSession) throw new Error('LifeLink sign-in could not be initialised.');
    const result = await client.auth.getSession();
    if (result.error) throw result.error;
    const token = result.data?.session?.access_token;
    if (!token) throw new Error('Sign in to LifeLink before using Search.');
    return token;
  }

  async function api(path, body) {
    const token = await accessToken();
    const configuredBase = typeof LL_CONFIG !== 'undefined' && LL_CONFIG.apiUrl
      ? String(LL_CONFIG.apiUrl)
      : API_FALLBACK;
    const base = configuredBase.replace(/\/+$/, '');
    const controller = new root.AbortController();
    const timeout = root.setTimeout(() => controller.abort(), 45000);
    try {
      const response = await root.fetch(base + path, {
        method: body ? 'POST' : 'GET',
        headers: {
          Authorization: 'Bearer ' + token,
          ...(body ? { 'Content-Type': 'application/json' } : {})
        },
        body: body ? JSON.stringify(body) : undefined,
        signal: controller.signal
      });
      let data = {};
      try { data = await response.json(); } catch (_) {}
      if (!response.ok) {
        const error = new Error(data.error || ('LifeLink Search HTTP ' + response.status));
        error.code = data.code;
        error.status = response.status;
        throw error;
      }
      return data;
    } finally {
      root.clearTimeout(timeout);
    }
  }

  function safeHttpUrl(value) {
    try {
      const url = new URL(String(value || ''), root.location.href);
      if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) return null;
      return url.href;
    } catch (_) {
      return null;
    }
  }

  async function refreshStatus(scope) {
    try {
      const data = await api('/api/search/status');
      const pages = Number(data.indexedPages) || 0;
      const sources = Number(data.activeSources) || 0;
      const pageCount = byId('lks-pages', scope);
      const sourceCount = byId('lks-sources', scope);
      if (pageCount) pageCount.textContent = pages.toLocaleString();
      if (sourceCount) sourceCount.textContent = sources.toLocaleString();
      setStatus('Index connected');
      if (!pages) {
        setNote('The independent index is connected and has ' + sources +
          ' active public sources, but no pages have been indexed yet. Search results will appear once the crawler has populated the index.');
      } else {
        setNote('Searching ' + pages.toLocaleString() + ' indexed pages from ' + sources +
          ' active public sources. Coverage is limited to pages LifeLink has actually crawled.');
      }
      return data;
    } catch (error) {
      setStatus(error.code === 'SEARCH_INDEX_NOT_CONFIGURED' ? 'Index setup required' : 'Index unavailable', true);
      setNote(error.message || 'The independent Search service could not be reached.');
      throw error;
    }
  }

  function showEmpty(scope, data) {
    const results = byId('lks-results', scope);
    if (!results) return;
    results.replaceChildren();
    const card = node('section', 'glass card');
    const heading = node('h2', '', 'No indexed pages matched yet');
    const message = Number(data.indexedPages) === 0
      ? 'LifeLink Search is connected, but its independent index currently contains no pages. The crawler must index public pages before searches can return results.'
      : 'No pages in the current LifeLink index matched this query. Try different words or contribute another public source.';
    card.append(heading, node('p', 'sub', message));
    const add = node('button', 'btn', '＋ Contribute a public source');
    add.type = 'button';
    add.addEventListener('click', () => openSourcePanel(scope));
    card.appendChild(add);
    results.appendChild(card);
  }

  function renderResults(data, scope) {
    const results = byId('lks-results', scope);
    const answer = byId('lks-answer', scope);
    const answerText = byId('lks-answer-text', scope);
    const answerNote = byId('lks-answer-note', scope);
    const count = byId('lks-result-count', scope);
    if (!results || !answer || !answerText || !answerNote) return;

    const items = Array.isArray(data.results) ? data.results : [];
    if (count) count.textContent = items.length + ' results · ' +
      (Number(data.indexedPages) || 0).toLocaleString() + ' pages indexed';

    answer.hidden = !data.answer && !data.answerError;
    answerText.textContent = data.answer || '';
    answerNote.textContent = data.answerError || data.coverageNote ||
      'AI answers use indexed excerpts only. Check the original sources for important information.';

    if (!items.length) {
      showEmpty(scope, data);
      return;
    }

    results.replaceChildren();
    items.forEach((result, index) => {
      const card = node('article', 'glass card');
      const meta = node('div', 'row', String(index + 1).padStart(2, '0') + ' · ' +
        String(result.host || '') + (result.indexedAt
          ? ' · Indexed ' + new Date(result.indexedAt).toLocaleDateString()
          : ''));
      meta.style.border = '0';
      meta.style.padding = '0';
      meta.style.fontSize = '10px';
      meta.style.color = 'var(--mut)';
      card.appendChild(meta);

      const url = safeHttpUrl(result.url);
      if (url) {
        const link = node('a', 'lks-result-link', result.title || result.host || url);
        link.href = url;
        link.rel = 'noopener noreferrer';
        link.style.display = 'block';
        link.style.fontWeight = '650';
        link.style.margin = '8px 0 5px';
        card.appendChild(link);
      } else {
        card.appendChild(node('b', '', result.title || result.host || 'Indexed page'));
      }
      if (result.description) card.appendChild(node('p', 'sub', result.description));
      if (result.excerpt) {
        const excerpt = node('p', 'sub', result.excerpt);
        excerpt.style.fontSize = '12px';
        excerpt.style.marginBottom = '0';
        card.appendChild(excerpt);
      }
      results.appendChild(card);
    });
  }

  async function search(query, scope) {
    const value = String(query || '').trim();
    const input = byId('lks-query', scope);
    const submit = byId('lks-submit', scope);
    const results = byId('lks-results', scope);
    const answer = byId('lks-answer', scope);
    if (value.length < 2) {
      setStatus('Enter at least two characters', true);
      if (input) input.focus();
      return;
    }
    if (searching) return;
    searching = true;
    const requestId = ++activeSearch;
    if (submit) {
      submit.disabled = true;
      submit.textContent = 'Searching…';
    }
    if (answer) answer.hidden = true;
    if (results) {
      results.replaceChildren(node('div', 'glass card', 'Searching LifeLink’s independent index…'));
    }
    setStatus('Searching');
    try {
      const data = await api('/api/search', { query: value, ai: true, limit: 12 });
      if (requestId !== activeSearch || getRoot() !== scope) return;
      renderResults(data, scope);
      setStatus('Search complete');
    } catch (error) {
      if (requestId !== activeSearch || getRoot() !== scope) return;
      if (results) {
        const card = node('div', 'glass card');
        card.appendChild(node('b', '', 'Search is currently unavailable'));
        card.appendChild(node('p', 'sub', error.message || 'The independent index could not process this query.'));
        results.replaceChildren(card);
      }
      setStatus(error.status === 401 ? 'Sign-in required' : 'Search unavailable', true);
    } finally {
      if (requestId === activeSearch) {
        searching = false;
        if (submit) {
          submit.disabled = false;
          submit.textContent = 'Search';
        }
      }
    }
  }

  function openSourcePanel(scope) {
    const panel = byId('lks-source-panel', scope);
    const button = byId('lks-add-source', scope);
    if (!panel) return;
    panel.hidden = false;
    if (button) button.setAttribute('aria-expanded', 'true');
    byId('lks-source-url', scope)?.focus();
  }

  function closeSourcePanel(scope) {
    const panel = byId('lks-source-panel', scope);
    const button = byId('lks-add-source', scope);
    if (panel) panel.hidden = true;
    if (button) button.setAttribute('aria-expanded', 'false');
  }

  async function contributeSource(url, scope) {
    const submit = byId('lks-source-submit', scope);
    const status = byId('lks-source-status', scope);
    if (submit) {
      submit.disabled = true;
      submit.textContent = 'Submitting…';
    }
    if (status) status.textContent = 'Submitting public source…';
    try {
      const result = await api('/api/search/seeds', { url: String(url || '').trim() });
      if (status) status.textContent = result.alreadyAdded
        ? 'That domain is already in the shared index.'
        : (result.message || 'Public source added to the crawl queue.');
      const input = byId('lks-source-url', scope);
      if (input) input.value = '';
      await refreshStatus(scope);
    } catch (error) {
      if (status) status.textContent = error.message || 'The source could not be added.';
    } finally {
      if (submit) {
        submit.disabled = false;
        submit.textContent = 'Contribute';
      }
    }
  }

  function mount() {
    const scope = getRoot();
    if (!scope) {
      mountedRoot = null;
      return false;
    }
    if (mountedRoot === scope && scope.dataset.lksMounted === 'true') return true;
    mountedRoot = scope;
    scope.dataset.lksMounted = 'true';

    byId('lks-form', scope)?.addEventListener('submit', event => {
      event.preventDefault();
      search(byId('lks-query', scope)?.value, scope);
    });
    byId('lks-add-source', scope)?.addEventListener('click', () => openSourcePanel(scope));
    byId('lks-source-cancel', scope)?.addEventListener('click', () => closeSourcePanel(scope));
    byId('lks-source-form', scope)?.addEventListener('submit', event => {
      event.preventDefault();
      contributeSource(byId('lks-source-url', scope)?.value, scope);
    });
    scope.querySelectorAll('[data-lks-query]').forEach(button => {
      button.addEventListener('click', () => {
        const query = button.getAttribute('data-lks-query') || '';
        const input = byId('lks-query', scope);
        if (input) input.value = query;
        search(query, scope);
      });
    });
    refreshStatus(scope).catch(() => {});
    return true;
  }

  root.LifeLinkSearchUI = { mount };
  root.addEventListener('hashchange', () => {
    if (root.location.hash.split('/')[0] === '#') mount();
  });
  if (root.document.readyState === 'loading') {
    root.document.addEventListener('DOMContentLoaded', mount, { once: true });
  } else {
    mount();
  }
})(typeof window !== 'undefined' ? window : null);
