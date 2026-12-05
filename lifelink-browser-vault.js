(function (root) {
  'use strict';
  const VERSION = 1, ITERATIONS = 310000, MAX_RECORDS = 5000;
  const encoder = new TextEncoder(), decoder = new TextDecoder();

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
  function cleanRecord(item, index) {
    if (!item || typeof item !== 'object') return null;
    let url;
    try {
      const parsed = new URL(String(item.url || ''));
      if (!['http:', 'https:'].includes(parsed.protocol) || parsed.username || parsed.password) return null;
      url = parsed.href;
    } catch (_) { return null; }
    const kind = item.kind === 'history' ? 'history' : 'bookmark';
    return {
      id: String(item.id || ('browser-' + index + '-' + Date.now())).slice(0, 120),
      title: String(item.title || url).slice(0, 180), url: url.slice(0, 2048),
      folder: String(item.folder || (kind === 'history' ? 'History' : 'Bookmarks')).slice(0, 220),
      kind, sourceBrowser: String(item.sourceBrowser || item.browser || '').slice(0, 80),
      sourceProfile: String(item.sourceProfile || item.profile || '').slice(0, 100),
      lastVisitedAt: Math.max(0, Number(item.lastVisitedAt) || 0)
    };
  }
  function cleanRecords(records) {
    const input = Array.isArray(records) ? records : [], out = [];
    for (let i = 0; i < input.length && out.length < MAX_RECORDS; i++) {
      const item = cleanRecord(input[i], i); if (item) out.push(item);
    }
    return out;
  }
  function mergeRecords(left, right) {
    const map = new Map();
    for (const raw of cleanRecords([...(Array.isArray(left) ? left : []), ...(Array.isArray(right) ? right : [])])) {
      const key = raw.kind + '|' + raw.url + '|' + raw.folder.toLowerCase(), existing = map.get(key);
      if (!existing) map.set(key, raw);
      else map.set(key, {
        ...existing,
        title: raw.lastVisitedAt >= existing.lastVisitedAt && raw.title ? raw.title : existing.title,
        lastVisitedAt: Math.max(existing.lastVisitedAt, raw.lastVisitedAt),
        sourceBrowser: existing.sourceBrowser || raw.sourceBrowser,
        sourceProfile: existing.sourceProfile || raw.sourceProfile
      });
    }
    return [...map.values()].slice(0, MAX_RECORDS);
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
        salt.length !== 16 || iv.length !== 12 || typeof vault.ciphertext !== 'string' || vault.ciphertext.length > 30000000)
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
