const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

process.env.TZ = 'America/New_York';

const html = fs.readFileSync('index.html', 'utf8');

const lineRuleStart = html.indexOf('.task-chart-line{');
const lineRuleEnd = html.indexOf('}', lineRuleStart);
assert.ok(lineRuleStart >= 0 && lineRuleEnd > lineRuleStart);
assert.doesNotMatch(html.slice(lineRuleStart,lineRuleEnd),/stroke-dasharray:none/,'patterned chart series must not have their SVG dash patterns reset by CSS');
assert.doesNotMatch(html,/set_task_chart\{|taskchartseries|taskchartanimation|taskchartcollision/,'Task Outcomes display controls must not be exposed to the UI or AI.');
assert.doesNotMatch(html,/Monthly task outcomes|Chart display controls|task-period-selector/,'Monthly charts and chart controls must be removed.');
const homeStatsStart=html.indexOf('function taskStatsHtml(){');
const homeStatsEnd=html.indexOf("document.addEventListener('toggle'",homeStatsStart);
assert.ok(homeStatsStart>=0&&homeStatsEnd>homeStatsStart,'Home Task Outcomes renderer must be present.');
assert.doesNotMatch(html.slice(homeStatsStart,homeStatsEnd),/taskOutcomeChart\('(daily|weekly)'\)|Daily task outcomes|Weekly task outcomes|task-outcomes-chart-section/,'The Home UI must no longer render either graph.');
assert.match(html,/class="task-bubbles-disclosure"/,'Active task bubbles must be presented in their own dropdown disclosure.');
assert.match(html,/class="task-calendar-disclosure"/,'Calendar activities must be presented in their own dropdown disclosure.');
assert.match(html,/const activeBubbleCount=openT\(\)\.length/,'The active task dropdown must display the live active-bubble count.');
assert.match(html,/activities\.length\+' open'/,'The calendar dropdown must display its live open-activity count.');
assert.match(html,/task-bubbles-disclosure\[open\]>summary:before/,'The active task dropdown must expose a visible expanded state.');
assert.match(html,/task-calendar-disclosure\[open\]>summary:before/,'The calendar dropdown must expose a visible expanded state.');


const datasetStart = html.indexOf('function taskOutcomeDataset(){');
const seriesStart = html.indexOf('const TASK_CHART_SERIES=', datasetStart);
assert.ok(datasetStart >= 0 && seriesStart > datasetStart, 'real task outcome dataset source must be present');

const coreStart = html.indexOf('function taskChartPreferences(){');
const snapshotStart = html.indexOf('function taskChartSnapshot(svg){', coreStart);
const outcomeStart = html.indexOf('function taskOutcomeChart(period){', snapshotStart);
const outcomeEnd = html.indexOf("\nfunction aiOrganiserMarkCalendarActivitySurfaced", outcomeStart);
assert.ok(coreStart >= 0 && snapshotStart > coreStart && outcomeStart > snapshotStart && outcomeEnd > outcomeStart);

const records = [
  { id:'completed-monday', status:'completed', createdAt:new Date(2026,11,6,10).getTime(), completedAt:new Date(2026,11,7,9).getTime() },
  { id:'dismissed-tuesday', status:'dismissed', createdAt:new Date(2026,11,7,8).getTime(), dismissedAt:new Date(2026,11,8,11).getTime(), dismissedOnAt:new Date(2026,11,8,12).getTime() },
  { id:'late-open', status:'open', createdAt:new Date(2026,11,5,8).getTime(), due:'2026-12-06' },
  { id:'on-track-open', status:'open', createdAt:new Date(2026,11,7,8).getTime(), due:'2026-12-15' }
];

let saveCount = 0;
const context = vm.createContext({
  Date, Math, Number, String, Array, Object, Map, Set, JSON, RegExp,
  TASK_CHART_SERIES: [
    { key:'completed', label:'Completed', color:'#269b70' },
    { key:'dismissed', label:'Dismissed', color:'#a477d1' },
    { key:'overdue', label:'Overdue', color:'#d65b70' },
    { key:'notCompleted', label:'Open / on track', color:'#5988e8' }
  ],
  S: { p:{wk:'Mon'}, tasks:[], taskHistory:[], calendarActivityOutcomes:[], taskChartPreferences:{} },
  U:{}, taskChartPendingSnapshot:null, taskChartRenderSequence:0,
  document:{ querySelector(){return null;}, querySelectorAll(){return [];} },
  window:{ matchMedia(){return {matches:false};} },
  requestAnimationFrame(){return 1;}, cancelAnimationFrame(){},
  save(){saveCount++;}, render(){},
  esc(value){return String(value);},
  isDate(value){return /^\d{4}-\d{2}-\d{2}$/.test(String(value));},
  ymd(date){
    const pad=value=>String(value).padStart(2,'0');
    return date.getFullYear()+'-'+pad(date.getMonth()+1)+'-'+pad(date.getDate());
  },
  recoveryModeIsActive(){return false;}
});

const setup = [
  html.slice(datasetStart,seriesStart),
  html.slice(coreStart,snapshotStart),
  html.slice(snapshotStart,outcomeStart),
  html.slice(outcomeStart,outcomeEnd),
  'globalThis.chart={taskOutcomeDataset,taskChartPreferences,taskChartBuildBuckets,taskChartAggregateBuckets,taskChartOverlapOffsets,taskChartDashPattern,taskOutcomeChart};'
].join('\n');
vm.runInContext(setup,context);
const chart=context.chart;

const now=new Date(2026,11,11,12,30);
const completedAt=new Date(2026,11,10,9).getTime();
const dismissedAt=new Date(2026,11,10,15).getTime();
context.S.taskHistory=[
 {id:'history-completed',taskId:'history-completed',due:'2026-12-09',due_at:'2026-12-09',status:'completed_late',createdAt:new Date(2026,11,8,8).getTime(),completedAt,completed_at:completedAt,closedAt:completedAt},
 {id:'history-dismissed',taskId:'history-dismissed',due:'2026-12-09',due_at:'2026-12-09',status:'dismissed',createdAt:new Date(2026,11,8,8).getTime(),dismissedAt,dismissed_at:dismissedAt,dismissal_date:'2026-12-09',closedAt:dismissedAt},
 {id:'history-untimed',taskId:'history-untimed',due:'2026-12-09',due_at:'2026-12-09',status:'completed_untimed',createdAt:new Date(2026,11,8,8).getTime(),completedAt:0,completed_at:0,closedAt:0},
 {id:'history-unplaceable',taskId:'history-unplaceable',status:'completed_untimed',createdAt:0,completedAt:0,completed_at:0,closedAt:0},
 {id:'history-future-untimed',taskId:'history-future-untimed',due:context.ymd(new Date(Date.now()+2*86400000)),status:'completed_untimed',createdAt:0,completedAt:0,completed_at:0,closedAt:0}
];
context.S.tasks=[
 {id:'live-completed',title:'Live completed',done:true,createdAt:new Date(2026,11,10,8).getTime(),due:'2026-12-11',completed_at:new Date(2026,11,11,9).getTime()},
 {id:'live-overdue',title:'Live overdue',done:false,createdAt:new Date(2026,11,7,8).getTime(),due:'2026-12-08'},
 {id:'live-open',title:'Live open',done:false,createdAt:new Date(2026,11,10,8).getTime(),due:'2026-12-15'},
 {id:'legacy-done',title:'Legacy done without timestamp',done:true,createdAt:new Date(2026,11,7,8).getTime(),due:'2026-12-08'}
];
context.S.calendarActivityOutcomes=[
 {trackable:true,sourceId:'calendar-completed',date:'2026-12-11',status:'completed',completedAt:new Date(2026,11,11,11).getTime(),title:'Calendar item'}
];
const realRecords=chart.taskOutcomeDataset();
assert.equal(realRecords.length,10,'saved task history, live tasks and trackable calendar outcomes must all reach the chart');
assert.equal(realRecords.find(item=>item.id==='history-completed').status,'completed');
assert.equal(realRecords.find(item=>item.id==='history-dismissed').status,'dismissed');
assert.equal(realRecords.find(item=>item.id==='live-overdue').status,'open');
assert.equal(realRecords.find(item=>item.id==='legacy-done').status,'completed','legacy completed tasks without a timestamp must not be reclassified as open');
assert.ok(realRecords.find(item=>item.id==='legacy-done').chartCompletedAt,'legacy completed live task must receive a plotted fallback date');
assert.equal(realRecords.find(item=>item.id==='legacy-done').estimatedOutcomeDate,true);
assert.ok(realRecords.find(item=>item.id==='history-untimed').chartCompletedAt,'completed_untimed history must receive a plotted fallback date');
assert.equal(realRecords.find(item=>item.id==='history-untimed').estimatedOutcomeDate,true);
assert.equal(realRecords.find(item=>item.id==='history-unplaceable').chartCompletedAt,0,'outcomes without any saved date must not be assigned a fabricated date');
assert.equal(realRecords.find(item=>item.id==='history-future-untimed').chartCompletedAt,0,'a future due date must not be mistaken for the creation date of an untimed completed task');
const realBuckets=chart.taskChartBuildBuckets('weekly',now,'Mon');
const realWeekly=chart.taskChartAggregateBuckets(realRecords,realBuckets,now,false,0);
assert.equal(realWeekly[1].completed,1,'untimed live completed tasks must be charted using their past due date');
assert.equal(realWeekly[1].estimatedCompletedCount,1,'the live task fallback date must be explicitly marked as estimated');
assert.equal(realWeekly[2].dismissed,1,'dismissed history must be assigned to its saved dismissal date');
assert.equal(realWeekly[2].completed,1,'completed_untimed history must be charted using its past due date');
assert.equal(realWeekly[2].estimatedCompletedCount,1,'the history fallback date must be explicitly marked as estimated');
assert.equal(realWeekly[3].completed,1,'completed history must be assigned to its exact completion timestamp');
assert.equal(realWeekly[4].completed,2,'live completed tasks and completed calendar outcomes must be included');
assert.equal(realWeekly[4].overdue,1,'live overdue tasks must be represented in the weekly series');
assert.equal(realWeekly[4].notCompleted,1,'live open tasks must be represented in the weekly series');

// A date-only legacy outcome on the current day must be included even when
// the graph is opened early in the morning; noon markers would appear future.
const earlyNow=new Date();
earlyNow.setHours(6,0,0,0);
const earlyDay=context.ymd(earlyNow);
const earlyCreated=new Date(earlyNow.getFullYear(),earlyNow.getMonth(),earlyNow.getDate()-1,8).getTime();
const savedHistory=context.S.taskHistory,savedTasks=context.S.tasks,savedCalendar=context.S.calendarActivityOutcomes;
context.S.taskHistory=[
 {id:'same-day-untimed-complete',taskId:'same-day-untimed-complete',due:earlyDay,due_at:earlyDay,status:'completed_untimed',createdAt:earlyCreated},
 {id:'same-day-dismissed',taskId:'same-day-dismissed',due:earlyDay,due_at:earlyDay,status:'dismissed',createdAt:earlyCreated,dismissal_date:earlyDay}
];
context.S.tasks=[];
context.S.calendarActivityOutcomes=[];
const earlyRecords=chart.taskOutcomeDataset();
const earlyBuckets=chart.taskChartBuildBuckets('weekly',earlyNow,'Mon');
const earlyWeekly=chart.taskChartAggregateBuckets(earlyRecords,earlyBuckets,earlyNow,false,0);
const earlyTodayIndex=earlyBuckets.findIndex(bucket=>bucket.start.getDate()===earlyNow.getDate()&&bucket.start.getMonth()===earlyNow.getMonth());
assert.equal(earlyRecords.find(item=>item.id==='same-day-untimed-complete').chartCompletedAt,new Date(earlyDay+'T00:00:00').getTime(),'date-only completed outcomes should be anchored at local midnight');
assert.equal(earlyRecords.find(item=>item.id==='same-day-dismissed').chartDismissedAt,new Date(earlyDay+'T00:00:00').getTime(),'date-only dismissals should be anchored at local midnight');
assert.equal(earlyWeekly[earlyTodayIndex].completed,1,'date-only completion must not disappear before midday');
assert.equal(earlyWeekly[earlyTodayIndex].dismissed,1,'date-only dismissal must not disappear before midday');
context.S.taskHistory=savedHistory;
context.S.tasks=savedTasks;
context.S.calendarActivityOutcomes=savedCalendar;

const mondayWeek=chart.taskChartBuildBuckets('weekly',now,'Mon');
assert.equal(mondayWeek.length,7);
assert.equal(mondayWeek[0].start.getDay(),1);
assert.equal(mondayWeek[0].start.getDate(),7);
assert.equal(mondayWeek[6].start.getDate(),13);
assert.ok(mondayWeek.every((bucket,index)=>
  bucket.start.getHours()===0&&bucket.end.getHours()===0&&bucket.end>bucket.start&&
  (index===0||bucket.start.getTime()===mondayWeek[index-1].end.getTime())
));

const sundayWeek=chart.taskChartBuildBuckets('weekly',now,'Sun');
assert.equal(sundayWeek[0].start.getDay(),0);
assert.equal(sundayWeek[0].start.getDate(),6);
assert.equal(sundayWeek[6].start.getDate(),12);

// Week containing the 2026 spring-forward date: calendar boundaries remain
// consecutive local midnights even though the first day lasts 23 hours.
const dstWeek=chart.taskChartBuildBuckets('weekly',new Date(2026,2,10,12),'Sun');
assert.equal(dstWeek[0].start.getMonth(),2);
assert.equal(dstWeek[0].start.getDate(),8);
assert.equal(dstWeek[0].end.getTime()-dstWeek[0].start.getTime(),23*60*60*1000);
assert.equal(dstWeek[1].start.getTime(),dstWeek[0].end.getTime());

const weekly=chart.taskChartAggregateBuckets(records,mondayWeek,now,false,0);
assert.equal(weekly.length,7);
assert.equal(weekly[0].label,'Mon');
assert.equal(weekly[0].completed,1);
assert.equal(weekly[0].dismissed,0);
assert.equal(weekly[1].dismissed,1);
assert.equal(weekly[1].overdue,1);
assert.equal(weekly[1].notCompleted,1);
assert.equal(weekly[5].future,true);
assert.equal(weekly[5].completed,0);

const rollingDays=chart.taskChartBuildBuckets('daily',now,'Mon');
assert.equal(rollingDays.length,7,'daily chart must cover the last seven calendar days');
assert.equal(rollingDays[0].start.getDate(),5);
assert.equal(rollingDays[6].start.getDate(),11);
assert.ok(rollingDays.every((bucket,index)=>bucket.end>bucket.start&&(index===0||bucket.start.getTime()===rollingDays[index-1].end.getTime())));

const overlapping=[
 {key:'completed',values:[0,2,3]},
 {key:'dismissed',values:[0,2,1]},
 {key:'overdue',values:[0,2,3]},
 {key:'notCompleted',values:[0,0,3]}
];
const separate=chart.taskChartOverlapOffsets(overlapping,3,'separate');
const patterned=chart.taskChartOverlapOffsets(overlapping,3,'patterned');
const natural=chart.taskChartOverlapOffsets(overlapping,3,'natural');
for(let i=0;i<3;i++){
 const allEqual=overlapping.every(item=>item.values[i]===overlapping[0].values[i]);
 if(allEqual){
  assert.equal(new Set(overlapping.map(item=>separate[item.key][i])).size,4);
  assert.equal(new Set(overlapping.map(item=>patterned[item.key][i])).size,4);
 }
 assert.ok(overlapping.every(item=>natural[item.key][i]===0));
 if(allEqual){
  assert.equal(separate[overlapping[0].key][i]+separate[overlapping[3].key][i],0,'horizontal offsets must be centred around the true data x-coordinate');
  assert.equal(patterned[overlapping[0].key][i]+patterned[overlapping[3].key][i],0,'patterned offsets must remain centred around the true data x-coordinate');
  assert.ok(overlapping.every(item=>Math.abs(separate[item.key][i])<=9),'marker separation must stay within a small horizontal jitter');
 }
}
assert.equal(chart.taskChartDashPattern('patterned',0),'');
assert.equal(chart.taskChartDashPattern('patterned',1),'9 4');
assert.equal(chart.taskChartDashPattern('patterned',2),'3 3');
assert.equal(chart.taskChartDashPattern('patterned',3),'12 3 2 3');
assert.equal(chart.taskChartDashPattern('natural',1),'');

const prefs=chart.taskChartPreferences();
assert.equal(prefs.period,'daily');
assert.deepEqual(Object.values(prefs.series),[true,true,true,true],'all four outcome lines must always remain visible');
assert.deepEqual(Object.values(prefs.colors),['#269b70','#a477d1','#d65b70','#5988e8'],'chart colours must use the fixed built-in palette');
assert.equal(prefs.animation,true);
assert.equal(prefs.lineWidth,3);
assert.equal(prefs.pointRadius,4);

const markup=chart.taskOutcomeChart('weekly');
assert.match(markup,/data-values="[^"]+"/,'weekly SVG must include values from the real workspace data');
assert.ok(markup.includes('Weekly task outcomes'));
assert.ok(markup.includes('data-point-count="7"'));
assert.equal((markup.match(/class="task-chart-line /g)||[]).length,4,'weekly chart must render all four outcome lines');
assert.ok(markup.includes('data-value="0"'),'every plotted marker must expose its exact count');
const zeroMarkers=[...markup.matchAll(/<circle class="task-chart-point [^"]+" data-series="[^"]+" data-value="0" cx="([^"]+)" cy="([^"]+)"/g)];
if(zeroMarkers.length>1){
 assert.equal(new Set(zeroMarkers.map(point=>point[2])).size,1,'coincident zero-count markers must remain on the exact zero baseline');
 assert.ok(new Set(zeroMarkers.map(point=>point[1])).size>1,'coincident markers must separate horizontally');
}
assert.ok(markup.includes('task-chart-line-halo'));
const lastHalo=markup.lastIndexOf('class="task-chart-line-halo ');
const firstLine=markup.indexOf('class="task-chart-line ');
const firstPoint=markup.indexOf('class="task-chart-point ');
assert.ok(lastHalo>=0&&firstLine>lastHalo&&firstPoint>firstLine,'contrast halos must render below every coloured series and point');
assert.ok(markup.includes('data-animation-duration="720"'));
assert.ok(markup.includes('stroke-width="3"'));
assert.ok(markup.includes('r="4"'));
assert.ok(markup.includes('Each day in the current local calendar week'));
assert.doesNotMatch(markup,/Chart display controls|Monthly/);
const dailyMarkup=chart.taskOutcomeChart('daily');
assert.ok(dailyMarkup.includes('Daily task outcomes · last seven days'));
assert.ok(dailyMarkup.includes('data-point-count="7"'));
assert.ok(dailyMarkup.includes('Each of the last seven local calendar days'));
assert.ok(dailyMarkup.includes('2 older outcome(s) are placed using the saved due date or creation date'));
assert.ok(dailyMarkup.includes('2 outcome(s) have no usable date and cannot be placed on the timeline.'));

console.log('LifeLink weekly task chart and AI display-control tests passed.');
