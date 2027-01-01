/* LifeLink AI governance — explicit, account-scoped source permissions and action policy. */
(function(root){
 'use strict';
 const SOURCE_KEYS=Object.freeze(['google','microsoft','browser','page','calendar','tasks']);
 const ACTIONS=Object.freeze(['createTask','updateTask','completeTask','classifyCalendar']);
 function normaliseSourcePermissions(value){
  const input=value&&typeof value==='object'&&!Array.isArray(value)?value:{};
  return Object.fromEntries(SOURCE_KEYS.map(key=>[key,input[key]===false?false:true]));
 }
 function sourceCategory(source){
  const kind=String(source?.kind||'').toLowerCase();
  const service=String(source?.service||'').toLowerCase();
  if(kind==='event'||/calendar/.test(service))return 'calendar';
  if(kind.startsWith('browser-')||['bookmark','history','tab','download','page'].includes(kind))return 'browser';
  if(kind==='page-intelligence'||kind==='webview-page')return 'page';
  if(/microsoft|outlook|teams|onedrive|excel|onenote/.test(service))return 'microsoft';
  if(/google|gmail|drive|google tasks/.test(service))return 'google';
  if(kind==='existing-task'||kind==='task'||kind==='task-feedback')return 'tasks';
  return null;
 }
 function isSourceAllowed(category,permissions){
  if(!SOURCE_KEYS.includes(category))return false;
  return normaliseSourcePermissions(permissions)[category]===true;
 }
 function filterPermittedSources(sources,permissions){
  return (Array.isArray(sources)?sources:[]).filter(source=>{
   const category=sourceCategory(source);
   return category!==null&&isSourceAllowed(category,permissions);
  });
 }
 function actionRequiresApproval(action,policy){
  if(!ACTIONS.includes(action))return true;
  const settings=policy&&typeof policy==='object'?policy:{};
  // Consequential completion is never auto-approved. Other AI mutations are
  // review-first unless the user has explicitly enabled that exact action.
  if(action==='completeTask')return true;
  return settings[action]!==true;
 }
 function canAutoApply(action,policy){
  return ACTIONS.includes(action)&&!actionRequiresApproval(action,policy);
 }
 const api={SOURCE_KEYS,ACTIONS,normaliseSourcePermissions,sourceCategory,isSourceAllowed,filterPermittedSources,actionRequiresApproval,canAutoApply};
 if(typeof module!=='undefined'&&module.exports)module.exports=api;
 if(root)root.LifeLinkAIGovernance=api;
})(typeof globalThis!=='undefined'?globalThis:this);
