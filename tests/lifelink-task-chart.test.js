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
const homeCalendarStart = html.indexOf('function taskCalendarActivitiesHtml(){');
const homeCalendarEnd = html.indexOf('\\nfunction taskOutcomeYearSummary', homeCalendarStart);
assert.ok(homeCalendarStart >= 0 && homeCalendarEnd > homeCalendarStart,
  'the Home calendar accordion renderer must remain independently identifiable.');
const homeCalendar = html.slice(homeCalendarStart, homeCalendarEnd);
assert.match(homeCalendar, /class="todo-section/,
  'Home must use the same Events accordion shell as the To Do page.');
assert.match(homeCalendar, /todo-event-group-bar/,
  'Home must use the To Do grouped-event accordion rows.');
assert.match(homeCalendar, /data-a="eventtick"/,
  'Home calendar occurrences must retain the To Do completion interaction.');
assert.match(homeCalendar, /data-a="todoEventGroup"/,
  'Home calendar event groups must retain the To Do expand/collapse interaction.');
assert.match(homeCalendar, /data-a="evedit"/,
  'Home local calendar events must retain the To Do event-opening interaction.');
assert.match(homeCalendar, /data-a="gcalopen"/,
  'Home Google Calendar events must retain the To Do event-opening interaction.');
assert.match(homeStats, /const activeBubbleCount=openT\\(\\)\\.length/,
  'the active task dropdown must display the current active count.');
console.log('LifeLink graph-removal and Task Outcomes summary tests passed.');


// Native dropdowns use one stable disclosure rule; height interpolation in Chromium/WebView2
// caused nested menu content to collapse or reflow while toggling.
assert.match(html, /lifelink-disclosure-stability-v1[\s\S]*?details::details-content[\s\S]*?block-size:auto!important[\s\S]*?transition:none!important/,
  'all native dropdowns must preserve intrinsic content height and native open/close behaviour.');
assert.doesNotMatch(html, /details::details-content\s*\{[^}]*block-size:0!important/,
  'no dropdown component may force its native disclosure body to zero height.');
assert.doesNotMatch(html, /interpolate-size:\s*allow-keywords/i,
  'dropdowns must not use unstable intrinsic-height interpolation.');

 
// Annual statistics must roll forward by calendar year without deleting archived history.
const annualStart=html.indexOf('function taskOutcomeYearSummary(');
const annualEnd=html.indexOf('\nfunction changeTaskStatsYear',annualStart);
assert.ok(annualStart>=0&&annualEnd>annualStart,'Annual outcome aggregation must be independently testable.');
const annualSource=html.slice(annualStart,annualEnd);
const annualSummary=Function('ymd','isDate',annualSource+'; return taskOutcomeYearSummary;')((date)=>date.toISOString().slice(0,10),(value)=>String(value).length===10&&String(value)[4]==='-'&&String(value)[7]==='-');
const at=(value)=>new Date(value+'T12:00:00').getTime();
const annualRecords=[
 {id:'c-2026',status:'completed',completedAt:at('2026-04-02')},
 {id:'d-2026',status:'dismissed',dismissedAt:at('2026-11-09')},
 {id:'c-2027',status:'completed',completedAt:at('2027-01-01')},
 {id:'open-2027',status:'open',createdAt:at('2027-01-01'),due:'2027-01-01'},
 {id:'old-open',status:'open',createdAt:at('2026-01-01'),due:'2026-01-02'}
];
const year2026=annualSummary(annualRecords,2026,new Date('2027-01-01T12:00:00'));
assert.equal(year2026.completed,1,'Last year must retain its completed outcomes.');
assert.equal(year2026.dismissed,1,'Last year must retain its dismissed outcomes.');
assert.equal(year2026.months.length,12,'Every year must include all twelve months.');
assert.equal(year2026.months[0].completed,0,'Months without activity must remain as zero buckets.');
assert.equal(year2026.months[3].completed,1,'Completed outcomes must be grouped by their actual completion date.');
assert.equal(year2026.months[10].dismissed,1,'Dismissed outcomes must be grouped by their actual dismissal date.');
assert.equal(year2026.open,0,'Historical years must not inherit current live open tasks.');
const year2027=annualSummary(annualRecords,2027,new Date('2027-01-01T12:00:00'));
assert.equal(year2027.completed,1,'New-year totals must start from the new calendar year.');
assert.equal(year2027.open,1,'Current-year open tasks must be counted separately.');
assert.equal(year2027.overdue,0,'A task due today must not be marked overdue.');
assert.match(html,/changeTaskStatsYear\(-1\)/,'Home statistics must allow reviewing the previous year.');
assert.match(html,/U\.taskStatsYear=selectedYear/,'The selected year must be normalised and retained during rendering.');
assert.match(html,/task-yearly-breakdown/,'Home statistics must show a monthly breakdown for the selected year.');
