const assert = require('node:assert/strict');
const fs = require('node:fs');

const html = fs.readFileSync('index.html', 'utf8');

// LifeLink no longer renders daily or weekly task graphs. Keep this regression
// test so a future change cannot silently reintroduce the graph UI.
assert.doesNotMatch(html, /taskChart|task-chart-|TASK_CHART_SERIES|taskOutcomeChart/,
  'daily/weekly graph rendering code and styling must remain removed.');
assert.doesNotMatch(html, /Monthly task outcomes|Chart display controls|task-period-selector|task-outcomes-chart-section/,
  'graph periods, chart settings and graph containers must not return.');

const homeStatsStart = html.indexOf('function taskStatsHtml(){');
const homeStatsEnd = html.indexOf("document.addEventListener('toggle'", homeStatsStart);
assert.ok(homeStatsStart >= 0 && homeStatsEnd > homeStatsStart,
  'the Home Task Outcomes renderer must remain present.');
const homeStats = html.slice(homeStatsStart, homeStatsEnd);

assert.match(homeStats, /taskOutcomeDataset\(\)/,
  'the compact numerical summary must continue to use real task outcome records.');
assert.match(homeStats, /task-outcomes-overview/,
  'the compact numerical Task Outcomes summary must remain visible.');
for (const label of ['Completed', 'Dismissed', 'Overdue', 'Open / on track']) {
  assert.ok(homeStats.includes("metric('" + label + "'"),
    'the numerical summary must retain the ' + label + ' metric.');
}
assert.match(homeStats, /Daily progress/,
  'the non-graph daily progress indicator must remain available.');
assert.match(homeStats, /task-bubbles-disclosure/,
  'active task bubbles must remain in their own dropdown.');
assert.match(html, /task-calendar-disclosure/,
  'calendar activities must remain in their own dropdown.');
assert.match(homeStats, /const activeBubbleCount=openT\(\)\.length/,
  'the active task dropdown must display the current active count.');
assert.match(html, /activities\.length\+' open/,
  'the calendar dropdown must display the current open-activity count.');

console.log('LifeLink graph-removal and Task Outcomes summary tests passed.');


// Native dropdowns use one stable disclosure rule; height interpolation in Chromium/WebView2
// caused nested menu content to collapse or reflow while toggling.
assert.match(html, /lifelink-disclosure-stability-v1[\s\S]*?details::details-content[\s\S]*?block-size:auto!important[\s\S]*?transition:none!important/,
  'all native dropdowns must preserve intrinsic content height and native open/close behaviour.');
assert.doesNotMatch(html, /details::details-content\s*\{[^}]*block-size:0!important/,
  'no dropdown component may force its native disclosure body to zero height.');
assert.doesNotMatch(html, /interpolate-size:\s*allow-keywords/i,
  'dropdowns must not use unstable intrinsic-height interpolation.');
