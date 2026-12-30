/* Shared Bubble workspace state helpers.
   Keep Bubble-only checkmarks and undo snapshots separate from the underlying
   task, resource and calendar records. */
(function(){
  "use strict";
  const own=(value)=>!!value&&typeof value==="object"&&!Array.isArray(value);
  const text=(value,max=180)=>String(value==null?"":value).trim().slice(0,max);
  const clone=value=>JSON.parse(JSON.stringify(value));
  const validDate=value=>/^\\d{4}-\\d{2}-\\d{2}$/.test(String(value||""))&&
    !Number.isNaN(new Date(String(value)+"T00:00:00").getTime());
  function ensureState(state){
    if(!own(state))return null;
    if(!Array.isArray(state.notes))state.notes=[];
    if(!Array.isArray(state.bubbles))state.bubbles=[];
    if(!own(state.bubbleChecklist))state.bubbleChecklist={};
    if(!Array.isArray(state.bubbleUndo))state.bubbleUndo=[];
    return state;
  }
  function bubbleChecks(state,bubbleId){
    ensureState(state);
    const key=text(bubbleId,240);
    if(!key)return null;
    if(!own(state.bubbleChecklist[key]))state.bubbleChecklist[key]={};
    return state.bubbleChecklist[key];
  }
  function checkKey(kind,itemId){
    const type=kind==="event"?"event":"resource";
    return type+":"+text(itemId,500);
  }
  function isChecked(state,bubbleId,kind,itemId){
    const checks=bubbleChecks(state,bubbleId);
    return !!(checks&&checks[checkKey(kind,itemId)]===true);
  }
  function setChecked(state,bubbleId,kind,itemId,checked){
    const checks=bubbleChecks(state,bubbleId),key=checkKey(kind,itemId);
    if(!checks||!key.endsWith(":"+text(itemId,500))||!text(itemId,500))return false;
    const next=checked===true;
    if(!!checks[key]===next)return false;
    if(next)checks[key]=true;else delete checks[key];
    return true;
  }
  function summary(tasks,resources,events){
    const list=Array.isArray(tasks)?tasks.filter(Boolean):[];
    const rank={high:3,medium:2,mid:2,low:1};
    let priority="Low";
    list.forEach(task=>{
      const value=String(task.pri||task.priority||"Medium").toLowerCase();
      if((rank[value]||2)>(rank[priority.toLowerCase()]||1))
        priority=value==="mid"?"Medium":value[0].toUpperCase()+value.slice(1);
    });
    const dates=list.map(task=>String(task.due||"").slice(0,10)).filter(validDate).sort();
    return {
      taskCount:list.length,
      resourceCount:Array.isArray(resources)?resources.filter(Boolean).length:0,
      eventCount:Array.isArray(events)?events.filter(Boolean).length:0,
      due:dates[0]||"",
      priority:list.length?priority:"Medium"
    };
  }
  function progress(state,bubbleId,tasks,resources,events){
    const taskList=Array.isArray(tasks)?tasks.filter(Boolean):[];
    const resourceList=Array.isArray(resources)?resources.filter(Boolean):[];
    const eventList=Array.isArray(events)?events.filter(Boolean):[];
    const completedTasks=taskList.filter(task=>task.done===true||String(task.status||"").startsWith("completed_")).length;
    const checkedResources=resourceList.filter(item=>isChecked(state,bubbleId,"resource",item.id)).length;
    const checkedEvents=eventList.filter(item=>isChecked(state,bubbleId,"event",item.id)).length;
    const total=taskList.length+resourceList.length+eventList.length;
    const completed=completedTasks+checkedResources+checkedEvents;
    return {total,completed,percent:total?Math.round(completed/total*100):0,
      completedTasks,checkedResources,checkedEvents};
  }
  function noteForBubble(state,bubbleId){
    ensureState(state);
    const key=text(bubbleId,240);
    if(!key)return null;
    return state.notes.find(note=>note&&String(note.bubbleId||"")===key)||null;
  }
  function ensureNote(state,bubbleId,title,taskIds,idFactory){
    ensureState(state);
    const key=text(bubbleId,240);
    if(!key)return null;
    const existing=noteForBubble(state,key);
    if(existing){
      existing.taskIds=Array.from(new Set([...(Array.isArray(existing.taskIds)?existing.taskIds:[]),...(Array.isArray(taskIds)?taskIds:[])].map(String)));
      return existing;
    }
    const id=typeof idFactory==="function"?String(idFactory()):"bubble-note:"+key+":"+Date.now().toString(36);
    const note={id,title:text(title,80)||"Bubble notes",body:"",inkStrokes:[],ts:Date.now(),
      bubbleId:key,taskIds:Array.from(new Set((Array.isArray(taskIds)?taskIds:[]).map(String)))};
    state.notes.push(note);
    return note;
  }
  function recordUndo(state,bubbleId,outcome,tasks,at){
    ensureState(state);
    const key=text(bubbleId,240);
    const snapshots=(Array.isArray(tasks)?tasks:[]).filter(task=>task&&task.id).map(clone);
    if(!key||!snapshots.length)return null;
    const entry={id:"bubble-undo:"+Date.now().toString(36)+":"+Math.random().toString(36).slice(2,8),
      bubbleId:key,outcome:outcome==="dismissed"?"dismissed":"completed",createdAt:Number(at)||Date.now(),
      tasks:snapshots};
    state.bubbleUndo.push(entry);
    state.bubbleUndo=state.bubbleUndo.slice(-40);
    return entry;
  }
  function latestUndo(state,bubbleId){
    ensureState(state);
    const key=text(bubbleId,240);
    return [...state.bubbleUndo].reverse().find(entry=>entry&&String(entry.bubbleId)===key&&Array.isArray(entry.tasks)&&entry.tasks.length)||null;
  }
  function takeUndo(state,bubbleId){
    const entry=latestUndo(state,bubbleId);
    if(!entry)return null;
    const index=state.bubbleUndo.findIndex(item=>item===entry);
    if(index>=0)state.bubbleUndo.splice(index,1);
    return clone(entry);
  }
  function discardUndoForTask(state,taskId){
    ensureState(state);
    const key=String(taskId||"");
    if(!key)return false;
    let changed=false;
    state.bubbleUndo=state.bubbleUndo.filter(entry=>{
      if(!entry||!Array.isArray(entry.tasks))return false;
      const previous=entry.tasks.length;
      entry.tasks=entry.tasks.filter(task=>String(task?.id||"")!==key);
      if(entry.tasks.length!==previous)changed=true;
      return entry.tasks.length>0;
    });
    return changed;
  }
  const api={ensureState,checkKey,isChecked,setChecked,summary,progress,noteForBubble,ensureNote,
    recordUndo,latestUndo,takeUndo,discardUndoForTask};
  window.LifeLinkBubbleWorkspace=api;
})();