const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const match = html.match(/const findTaskMatches=\([\s\S]*?\n\};/);
assert.ok(match, 'the shared task matcher must exist');

const ymd = date => {
  const year = date.getFullYear(), month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return year + '-' + month + '-' + day;
};
const add = days => { const date = new Date(); date.setDate(date.getDate() + days); return ymd(date); };
const parseWhen = query => {
  let rest = String(query), date = '';
  const explicit = rest.match(/\b(\d{4}-\d{2}-\d{2})\b/);
  if (explicit) { date = explicit[1]; rest = rest.replace(explicit[0], ' '); }
  else if (/\btomorrow\b/i.test(rest)) { date = add(1); rest = rest.replace(/\btomorrow\b/i, ' '); }
  else if (/\bnext\s+week\b/i.test(rest)) { date = add(7); rest = rest.replace(/\bnext\s+week\b/i, ' '); }
  return { date, rest };
};

const tasks = [
  { id:'chem-tomorrow', n:1, title:'Chemistry homework', notes:'Finish the worksheet', due:add(1), done:false },
  { id:'chem-later', n:2, title:'Chemistry homework', notes:'Review questions', due:add(2), done:false },
  { id:'history-tomorrow', n:3, title:'History homework', notes:'Read the chapter', due:add(1), done:false },
  { id:'next-week', n:4, title:'Science project', notes:'Prepare the model', due:add(new Date().getDay() === 0 ? 7 : 7 - new Date().getDay()), done:false },
  { id:'outside-next-week', n:5, title:'Science project extension', notes:'Extra work', due:add(new Date().getDay() === 0 ? 14 : 14 - new Date().getDay()), done:false }
];
const find = vm.runInNewContext('(()=>{const S={tasks};const ymdFn=ymd;const addFn=add;const parseWhenFn=parseWhen;const ymd=ymdFn,add=addFn,parseWhen=parseWhenFn;\n'+match[0]+';return findTaskMatches})()', { tasks, ymd, add, parseWhen, Date, Set, String, Array, Math });
assert.deepEqual(Array.from(find('find chemistry homework tomorrow', true), task => task.id), ['chem-tomorrow'],
  'task search should combine title tokens with an explicit due date');
const nextWeek = find('find tasks due next week', true).map(task => task.id);
assert.ok(nextWeek.includes('next-week'), 'next-week search should include tasks anywhere in the next calendar week');
assert.ok(!nextWeek.includes('outside-next-week'), 'next-week search should not leak into the following week');
console.log('LifeLink date-aware task search tests passed.');
