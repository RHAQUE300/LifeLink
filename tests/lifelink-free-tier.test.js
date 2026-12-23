const fs = require('node:fs');
const assert = require('node:assert/strict');

const worker = fs.readFileSync('cloudflare-worker.js', 'utf8');
const routeStart = worker.indexOf('const requestedRaw = typeof body.model');
const routeEnd = worker.indexOf('const latestUserMessage =', routeStart);
assert.ok(routeStart >= 0 && routeEnd > routeStart, 'AI request route must be present');
const route = worker.slice(routeStart, routeEnd);

assert.ok(route.includes('const requested = ["auto", "openrouter"].includes(requestedRaw) ? requestedRaw : "auto"'),
  'Only Auto and the free OpenRouter route may be requested.');
assert.ok(route.includes('const order = ["openrouter"]'),
  'Hosted AI must only call the free-model router; paid providers must never be fallback candidates.');
assert.ok(route.includes('if (mediaMode)') && route.includes('FREE_MODE_MEDIA_UNSUPPORTED'),
  'Unsupported attachments must fail closed in free mode instead of calling a paid multimodal provider.');
assert.ok(!route.includes('askGeminiMultimodal') && !route.includes('askGemini(') && !route.includes('askGroq('),
  "The free AI route must not invoke Gemini or Groq behind the user's back.");
assert.ok(worker.includes('model: "openrouter/free"'),
  'OpenRouter requests must use the zero-priced free model router.');
const titleStart = worker.indexOf('const latestUserMessage =', routeEnd);
const titleEnd = worker.indexOf('const process = [', titleStart);
assert.ok(titleStart > 0 && titleEnd > titleStart);
assert.ok(!worker.slice(titleStart, titleEnd).includes('PROVIDERS['),
  'Chat titles must be generated locally, not consume a second free-model request.');
console.log('LifeLink zero-cost AI routing tests passed.');
