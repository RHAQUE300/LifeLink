const assert=require('node:assert/strict');
const fs=require('node:fs');
const html=fs.readFileSync('index.html','utf8');
const vault=fs.readFileSync('lifelink-browser-vault.js','utf8');

assert.ok(vault.includes("'page'"),'encrypted vault must accept WebView2 page captures');
assert.ok(vault.includes("pageText: String(item.pageText || '').slice(0, 12000)"),
  'page text must be bounded before encryption');
assert.ok(vault.includes("pages.slice(0, 80)"),'the vault must cap retained page snapshots');
assert.ok(vault.includes("if (item.kind === 'page') return ['page', ...source, item.url].join('|')"),
  'rereading a URL must replace its prior page record');

assert.ok(html.includes('function aiOrganiserSafeBrowserUrl(value)'),
  'AI browser URLs must be checked for safe HTTP(S) destinations and stripped of auth parameters');
assert.ok(html.includes('function aiOrganiserCollectBrowser(sources,warnings)'),
  'AI organiser must collect stored browser evidence');
assert.ok(html.includes('lifeLinkBrowserPublicRead()')&&html.includes('lifeLinkBrowserVaultRecords'),
  'browser analysis must consume existing LifeLink library and vault records');
assert.ok(html.includes('const allowed=new Set(["bookmark","history","tab","download","page"])'),
  'only non-secret metadata and deliberately-read page captures may reach the AI provider');
assert.ok(html.includes('browser-v1:page:')&&html.includes('browser-v1:activity:'),
  'both page captures and imported browsing activity must become evidence sources');
assert.ok(html.includes('aiOrganiserCollectBrowser(sources,warnings);'),
  'browser evidence must enter the existing AI organiser task pipeline');
assert.ok(html.includes('"browser-page":5')&&html.includes('"browser-activity":2'),
  'read page content should rank above metadata-only browsing activity');
assert.ok(html.includes('source.kind==="browser-page"?4400:source.kind==="browser-activity"?4200'),
  'page text and activity batches must have bounded prompt sizes');
assert.ok(html.includes('const batchSize=6,totalBatches=Math.ceil(group.records.length/batchSize)'),
  'large browsing histories must be split into stable batches instead of truncated to a few records');
assert.ok(html.includes('sources.length>=7500')&&html.includes('hashKeys.length>8000'),
  'the organiser must retain enough source identities to work through large imported libraries');
assert.ok(html.includes('Prepare a Teams post about [topic]')&&html.includes('Draft email to [person] about [subject]'),
  'AI should recognise when a response or Teams post preparation task is appropriate');
assert.ok(html.includes('Never send email, submit replies, publish Teams posts'),
  'the organiser must only create reviewable tasks, never send or publish');
assert.ok(html.includes('async function lifeLinkBrowserVaultStorePageSnapshot(model)'),
  'a page explicitly read from WebView2 must be saved in the encrypted vault');
assert.ok(html.includes('lifeLinkBrowserVaultQueueMergeAndSave([record],true)'),
  'page capture persistence must use the encrypted vault write queue');
assert.ok(html.includes('retainedForAnalysis=await lifeLinkBrowserVaultStorePageSnapshot(model)'),
  'WebView2 page reading must retain the capture for later analysis');
assert.ok(html.includes('id="ai-org-browser"')&&html.includes('browserSourcesEnabled!==false'),
  'users must have an independent browser analysis setting');
assert.ok(html.includes("e.target.id==='ai-org-browser'"),
  'the browser-analysis preference must be persisted');
assert.ok(html.includes('Deliberately read page text is sent to your selected LifeLink AI provider'),
  'the UI must disclose AI processing of deliberately read page text');
assert.ok(html.includes('Encrypted history and page captures are analysed only while the Browser Vault is unlocked'),
  'the UI must explain the unlock requirement for protected browsing records');
assert.ok(html.includes('Saved passwords, cookies, personal autofill and payment details are excluded'),
  'the UI must disclose that sensitive vault categories are excluded');

console.log('LifeLink browser-to-task intelligence regression tests passed.');
