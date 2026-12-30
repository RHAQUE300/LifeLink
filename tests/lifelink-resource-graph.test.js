const assert=require('node:assert/strict');const fs=require('node:fs');const vm=require('node:vm');
const window={};vm.runInNewContext(fs.readFileSync('lifelink-resource-graph.js','utf8'),{window,URL,Date,Math,String,Number,Array,Set,Object,Map});
const graph=window.LifeLinkResourceGraph;assert.ok(graph);
const state={resources:[
{id:'task-a',title:'Chemistry assignment brief',url:'https://school.example/chemistry/brief',taskIds:['task-1'],eventIds:[],bubbleIds:['bubble-1']},
{id:'task-b',title:'Chemistry assignment rubric',url:'https://school.example/chemistry/rubric',taskIds:['task-1'],eventIds:[],bubbleIds:['bubble-1']},
{id:'similar-a',title:'Physics revision guide',url:'https://school.example/physics/guide',taskIds:[],eventIds:[],bubbleIds:[]},
{id:'similar-b',title:'Physics revision notes',url:'https://school.example/physics/notes',taskIds:[],eventIds:[],bubbleIds:[]},
{id:'unrelated',title:'Weather forecast',url:'https://school.example/weather',taskIds:[],eventIds:[],bubbleIds:[]}
],resourceIndex:{sources:{}}};
const result=graph.reconcile(state);assert.equal(result.changed,true);
const strong=graph.relatedTo(state,'task-a');assert.ok(strong.some(x=>x.resource.id==='task-b'),'resources attached to the same task must form a high-confidence relationship');
const suggestions=graph.suggestions(state);assert.ok(suggestions.some(x=>x.resources.some(r=>r.id==='similar-a')&&x.resources.some(r=>r.id==='similar-b')),'similar resource titles and paths should create reviewable suggestions');
assert.ok(!graph.relatedTo(state,'unrelated').length,'same-domain browsing alone must not create automatic relationships');
const suggestion=suggestions.find(x=>x.resources.some(r=>r.id==='similar-a')&&x.resources.some(r=>r.id==='similar-b'));
assert.equal(graph.accept(state,suggestion.relation.id),true);assert.ok(graph.relatedTo(state,'similar-a').some(x=>x.resource.id==='similar-b'));
assert.equal(graph.dismiss(state,suggestion.relation.id),true);
const manualState={resources:[{id:'a',title:'A',url:'https://a.example'},{id:'b',title:'B',url:'https://b.example'}],resourceIndex:{sources:{}}};
assert.equal(graph.link(manualState,'a','b'),true);assert.equal(graph.relatedTo(manualState,'a').length,1);
const manualRelation=manualState.resourceIndex.relations[0];assert.equal(graph.unlink(manualState,manualRelation.id),true);assert.equal(graph.relatedTo(manualState,'a').length,0);manualState.resources[0].title='A changed title';graph.reconcile(manualState);assert.equal(graph.relatedTo(manualState,'a').length,0,'a manually removed relation must not silently reappear during reconciliation');
console.log('LifeLink Resource Graph tests passed.');