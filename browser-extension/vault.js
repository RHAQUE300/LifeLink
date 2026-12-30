(function (root) {
  'use strict';
  const VERSION = 1, ITERATIONS = 310000, MAX_RECORDS = 20000, MAX_BYTES = 25 * 1024 * 1024;
  const encoder = new TextEncoder(), decoder = new TextDecoder();
  const allowedKinds = new Set(['bookmark','history','credential','cookie','tab','download','autofill','payment','page']);
  const allowedAutofillFields = new Set(['name','given-name','additional-name','family-name','email','tel','organization','address-line1','address-line2','address-level2','address-level1','postal-code','country-name']);

  function bytesToBase64(bytes) {
    let binary = '';
    for (let offset = 0; offset < bytes.length; offset += 0x8000)
      binary += String.fromCharCode(...bytes.subarray(offset, offset + 0x8000));
    return btoa(binary);
  }
  function base64ToBytes(value) {
    const binary = atob(String(value || '')), bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
    return bytes;
  }
  function safeUrl(value, preserveHash=false) {
    try {
      const parsed = new URL(String(value || ''));
      if (!['http:', 'https:'].includes(parsed.protocol) || parsed.username || parsed.password) return null;
      if (!preserveHash) parsed.hash = '';
      return parsed;
    } catch (_) { return null; }
  }
  function stableRecordId(item, kind, url, folder, sourceBrowser, sourceProfile) {
    const identity = [kind, sourceBrowser, sourceProfile, url, folder,
      kind === 'cookie' ? [item.domain || '', item.path || '/', item.name || '', item.storeId || ''] :
      kind === 'credential' ? [item.username || ''] :
      kind === 'autofill' ? [item.profileId || '', item.field || ''] :
      kind === 'payment' ? [item.profileId || '', item.holder || '', item.lastFour || item.cardNumber?.slice(-4) || '', item.expiryMonth || '', item.expiryYear || '', item.brand || ''] :
      kind === 'bookmark' || kind === 'history' ? [] : [item.title || '']].flat();
    let hash = 2166136261;
    for (const char of JSON.stringify(identity)) {
      hash ^= char.charCodeAt(0);
      hash = Math.imul(hash, 16777619);
    }
    return 'browser-' + (hash >>> 0).toString(36);
  }

  function cleanRecord(item, index) {
    if (!item || typeof item !== 'object') return null;
    const kind = allowedKinds.has(item.kind) ? item.kind : 'bookmark';
    let parsed = safeUrl(item.url || item.origin, kind === 'tab' || kind === 'page');
    if (!parsed && kind === 'cookie' && item.domain) {
      const host = String(item.domain).replace(/^\./, '');
      parsed = safeUrl((item.secure ? 'https://' : 'http://') + host + (item.path || '/'));
    }
    if (!parsed) return null;
    const url = parsed.href;
    const base = {
      id: String(item.id || stableRecordId(item, kind, url, String(item.folder || ''), String(item.sourceBrowser || item.browser || ''), String(item.sourceProfile || item.profile || ''))).slice(0, 160),
      title: String(item.title || (kind === 'cookie' ? String(item.name || 'Cookie') : url)).slice(0, 220),
      url: url.slice(0, 2048),
      folder: String(item.folder || (kind === 'history' ? 'History' : kind === 'credential' ? 'Passwords' : kind === 'cookie' ? 'Site sessions' : 'Bookmarks')).slice(0, 220),
      kind,
      sourceBrowser: String(item.sourceBrowser || item.browser || '').slice(0, 80),
      sourceProfile: String(item.sourceProfile || item.profile || '').slice(0, 100),
      lastVisitedAt: Math.max(0, Number(item.lastVisitedAt) || 0),
      updatedAt: Math.max(0, Number(item.updatedAt) || Date.now())
    };
    if (kind === 'credential') {
      const username = String(item.username || '').slice(0, 1024);
      const password = String(item.password || '').slice(0, 8192);
      if (!username && !password) return null;
      return { ...base, username, password, notes: String(item.notes || '').slice(0, 4000) };
    }
    if (kind === 'autofill') {
      const field = String(item.field || '').trim().toLowerCase();
      const value = String(item.value || '').slice(0, 4000);
      if (!allowedAutofillFields.has(field) || !value.trim()) return null;
      return {
        ...base,
        profileId: String(item.profileId || item.id || '').slice(0, 160),
        profileName: String(item.profileName || item.title || item.label || 'Personal').slice(0, 120),
        field,
        value,
        label: String(item.label || field).slice(0, 220)
      };
    }
    if (kind === 'payment') {
      const cardNumber = String(item.cardNumber || '').replace(/[^0-9]/g, '').slice(0, 19);
      return { ...base, holder: String(item.holder || '').slice(0, 220), brand: String(item.brand || '').slice(0, 80), lastFour: String(item.lastFour || '').replace(/[^0-9]/g, '').slice(-4), expiryMonth: String(item.expiryMonth || '').slice(0, 2), expiryYear: String(item.expiryYear || '').slice(0, 4), ...(cardNumber ? { cardNumber } : {}) };
    }
    if (kind === 'page') {
      const metadata = item.metadata && typeof item.metadata === 'object' ? item.metadata : {};
      return {
        ...base,
        pageText: String(item.pageText || '').slice(0, 12000),
        capturedAt: Math.max(0, Number(item.capturedAt) || base.updatedAt),
        sourceKind: String(item.sourceKind || 'desktop-webview2').slice(0, 40),
        metadata: {
          siteName: String(metadata.siteName || '').slice(0, 180),
          description: String(metadata.description || '').slice(0, 500),
          author: String(metadata.author || '').slice(0, 160),
          publishedAt: String(metadata.publishedAt || '').slice(0, 80),
          headings: Array.isArray(metadata.headings) ? metadata.headings.slice(0, 40).map(value => String(value).slice(0, 120)) : [],
          structuredTypes: Array.isArray(metadata.structuredTypes) ? metadata.structuredTypes.slice(0, 20).map(value => String(value).slice(0, 80)) : []
        }
      };
    }
    if (kind === 'cookie') {
      const domain = String(item.domain || parsed.hostname).replace(/^\./, '').toLowerCase().slice(0, 255);
      if (!domain || !/^[a-z0-9.-]+$/i.test(domain)) return null;
      const sameSite = ['no_restriction','lax','strict','unspecified'].includes(String(item.sameSite))
        ? String(item.sameSite) : 'unspecified';
      return {
        ...base,
        name: String(item.name || '').slice(0, 256),
        value: String(item.value || '').slice(0, 4096),
        domain, path: String(item.path || '/').slice(0, 2048),
        secure: item.secure === true, httpOnly: item.httpOnly === true,
        hostOnly: item.hostOnly === true, session: item.session === true,
        sameSite,
        ...(Number.isFinite(Number(item.expirationDate)) && Number(item.expirationDate) > 0
          ? { expirationDate: Number(item.expirationDate) } : {}),
        ...(item.storeId ? { storeId: String(item.storeId).slice(0, 100) } : {}),
        ...(item.partitionKey && typeof item.partitionKey === 'object'
          ? { partitionKey: item.partitionKey } : {})
      };
    }
    if (kind === 'tab' || kind === 'download') {
      return { ...base, metadata: item.metadata && typeof item.metadata === 'object' ? item.metadata : {} };
    }
    return base;
  }
  function cleanRecords(records) {
    const input = Array.isArray(records) ? records : [], out = [];
    for (let i = 0; i < input.length && out.length < MAX_RECORDS; i++) {
      const item = cleanRecord(input[i], i); if (item) out.push(item);
    }
    const pages = out.filter(item => item.kind === 'page').sort((a, b) => b.updatedAt - a.updatedAt);
    if (pages.length > 80) {
      const retained = new Set(pages.slice(0, 80).map(item => item.id));
      return out.filter(item => item.kind !== 'page' || retained.has(item.id));
    }
    return out;
  }
  function recordKey(item) {
    const source = [item.sourceBrowser || '', item.sourceProfile || ''];
    if (item.kind === 'cookie')
      return ['cookie', ...source, item.domain, item.path, item.name, item.storeId || '', JSON.stringify(item.partitionKey || {})].join('|');
    if (item.kind === 'credential') return ['credential', ...source, item.url, item.username].join('|');
    if (item.kind === 'autofill') return ['autofill', ...source, item.profileId, item.field].join('|');
    if (item.kind === 'payment')
      return ['payment', ...source, item.url, item.profileId || '', item.holder || '', item.lastFour || '', item.expiryMonth || '', item.expiryYear || '', item.brand || ''].join('|');
    if (item.kind === 'bookmark' || item.kind === 'history')
      return [item.kind, ...source, item.url, item.folder.toLowerCase()].join('|');
    if (item.kind === 'tab' || item.kind === 'download')
      return [item.kind, ...source, item.url, item.folder.toLowerCase(), item.title].join('|');
    if (item.kind === 'page') return ['page', ...source, item.url].join('|');
    return [item.kind, item.id].join('|');
  }
  function comparableRecord(item) {
    const copy = { ...item };
    delete copy.id;
    delete copy.updatedAt;
    return JSON.stringify(copy);
  }
  function mergeRecords(left, right) {
    const map = new Map();
    for (const raw of cleanRecords(Array.isArray(left) ? left : [])) {
      const key = recordKey(raw);
      const existing = map.get(key);
      if (!existing || raw.updatedAt >= existing.updatedAt) map.set(key, raw);
    }
    for (const raw of cleanRecords(Array.isArray(right) ? right : [])) {
      const key = recordKey(raw), existing = map.get(key);
      if (!existing) {
        map.set(key, raw);
        continue;
      }
      // Native browser scans often have no source modified timestamp. If the
      // actual record payload is identical, retain the stored record and its
      // timestamp so a ten-second scan is idempotent.
      if (comparableRecord(existing) === comparableRecord(raw)) continue;
      if (raw.updatedAt >= existing.updatedAt) map.set(key, { ...existing, ...raw });
      else map.set(key, { ...raw, ...existing });
    }
    // Enforce per-kind retention after both sides have been merged; otherwise
    // two individually capped page lists can double the retained page count.
    return cleanRecords([...map.values()]);
  }
  async function deriveKey(passphrase, salt, iterations) {
    const material = await root.crypto.subtle.importKey('raw', encoder.encode(String(passphrase)), 'PBKDF2', false, ['deriveKey']);
    return root.crypto.subtle.deriveKey({ name:'PBKDF2', salt, iterations, hash:'SHA-256' },
      material, { name:'AES-GCM', length:256 }, false, ['encrypt','decrypt']);
  }
  async function seal(records, key, previous) {
    if (!key) throw new Error('The encrypted browser vault is locked.');
    const iv = root.crypto.getRandomValues(new Uint8Array(12)), clean = cleanRecords(records);
    const payload = encoder.encode(JSON.stringify({ version:VERSION, records:clean }));
    if (payload.byteLength > MAX_BYTES) throw new Error('The vault is over its 25 MB encrypted-data limit. Remove large imports and try again.');
    const ciphertext = await root.crypto.subtle.encrypt({
      name:'AES-GCM', iv, additionalData:encoder.encode('LifeLink Browser Vault v1')
    }, key, payload);
    return {
      version:VERSION, kdf:'PBKDF2-SHA256', iterations:Number(previous && previous.iterations) || ITERATIONS,
      salt:String(previous && previous.salt || ''), iv:bytesToBase64(iv),
      ciphertext:bytesToBase64(new Uint8Array(ciphertext)), recordCount:clean.length, updatedAt:Date.now()
    };
  }
  async function create(passphrase, records) {
    const phrase = String(passphrase || '');
    if (phrase.length < 12) throw new Error('Use a vault passphrase with at least 12 characters.');
    const salt = root.crypto.getRandomValues(new Uint8Array(16)), key = await deriveKey(phrase, salt, ITERATIONS);
    const shell = { version:VERSION, kdf:'PBKDF2-SHA256', iterations:ITERATIONS, salt:bytesToBase64(salt) };
    return { key, vault:await seal(records, key, shell) };
  }
  async function open(vault, key) {
    if (!vault || vault.version !== VERSION || vault.kdf !== 'PBKDF2-SHA256')
      throw new Error('This browser vault version is not supported.');
    const iterations = Number(vault.iterations), salt = base64ToBytes(vault.salt), iv = base64ToBytes(vault.iv);
    if (!Number.isInteger(iterations) || iterations < 100000 || iterations > 1000000 ||
        salt.length !== 16 || iv.length !== 12 || typeof vault.ciphertext !== 'string' || vault.ciphertext.length > 50000000)
      throw new Error('The encrypted browser vault is incomplete or invalid.');
    try {
      const plaintext = await root.crypto.subtle.decrypt({
        name:'AES-GCM', iv, additionalData:encoder.encode('LifeLink Browser Vault v1')
      }, key, base64ToBytes(vault.ciphertext));
      const payload = JSON.parse(decoder.decode(plaintext));
      if (!payload || payload.version !== VERSION || !Array.isArray(payload.records)) throw new Error('Invalid vault payload.');
      return cleanRecords(payload.records);
    } catch (_) {
      throw new Error('That passphrase did not unlock this browser vault. Check it and try again.');
    }
  }
  async function unlock(vault, passphrase) {
    if (!vault || vault.version !== VERSION || vault.kdf !== 'PBKDF2-SHA256')
      throw new Error('This browser vault version is not supported.');
    const salt = base64ToBytes(vault.salt), iterations = Number(vault.iterations);
    if (!Number.isInteger(iterations) || iterations < 100000 || iterations > 1000000 || salt.length !== 16)
      throw new Error('The encrypted browser vault has invalid encryption settings.');
    const key = await deriveKey(passphrase, salt, iterations);
    const records = await open(vault, key);
    return { key, records };
  }
  root.LifeLinkBrowserVault = Object.freeze({ version:VERSION, maxRecords:MAX_RECORDS, cleanRecords, mergeRecords, create, unlock, open, seal });
})(typeof window !== 'undefined' ? window : globalThis);
