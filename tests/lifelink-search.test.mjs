import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import {safePublicUrl,normaliseSeedUrl,buildFtsQuery,extractHtmlPage,robotsAllows,runLifeLinkSearchCrawler,handleLifeLinkSearchRequest} from "../lifelink-search-worker.js";
assert.equal(safePublicUrl("javascript:alert(1)"),null);
assert.equal(safePublicUrl("http://127.0.0.1/"),null);
assert.equal(safePublicUrl("http://localhost/"),null);
assert.equal(safePublicUrl("https://example.com/a#x").href,"https://example.com/a");
assert.equal(normaliseSeedUrl("https://example.com/path?q=1").href,"https://example.com/");
assert.equal(normaliseSeedUrl("file:///etc/passwd"),null);
assert.equal(buildFtsQuery("LifeLink search engine"),'"lifelink"* AND "search"* AND "engine"*');
assert.equal(buildFtsQuery("Search search engine!"),'"search"* AND "engine"*',"FTS query terms should be deduplicated and punctuation-safe");
const workerSource=fs.readFileSync(new URL("../lifelink-search-worker.js",import.meta.url),"utf8");
assert.ok(workerSource.includes("snippet(lifelink_search_fts,3"),"FTS snippet must target the body column");
assert.ok(workerSource.includes("bm25(lifelink_search_fts,0.0,8.0,3.0,1.0"),"BM25 must specify all FTS column weights");
assert.equal(robotsAllows("User-agent: *\nDisallow: /private\nAllow: /private/public","/private/a"),false);
assert.equal(robotsAllows("User-agent: *\nDisallow: /private\nAllow: /private/public","/private/public/x"),true);
const p=extractHtmlPage('<title>Example &amp; Test</title><meta name="description" content="A useful page"><p>Searchable text</p><script>secret()</script><a href="/next">Next</a>',"https://example.com/");
assert.equal(p.title,"Example & Test");assert.equal(p.description,"A useful page");assert.ok(p.body.includes("Searchable text"));assert.ok(!p.body.includes("secret"));assert.deepEqual(p.links,["https://example.com/next"]);

const crawlerQueries=[];
const crawlerDb={
 prepare(sql){return{bind(...params){crawlerQueries.push({sql,params});return{
  all:async()=>sql.startsWith("SELECT id,url,host,depth,attempts FROM lifelink_search_queue")?{results:[]}:
   sql.startsWith("SELECT url,host FROM lifelink_search_seeds")?{results:[{url:"https://example.org/",host:"example.org"}]}:{results:[]},
  run:async()=>({success:true})
 }}}},
 batch:async statements=>{crawlerQueries.push(...statements.map(x=>({sql:x.sql,params:x.params})));return{success:true}}
};
await runLifeLinkSearchCrawler({LIFELINK_SEARCH_DB:crawlerDb});
assert.ok(crawlerQueries.some(x=>x.sql?.includes("last_crawled_at<=?")),"only stale seeds should be selected for refresh");
assert.ok(crawlerQueries.some(x=>x.sql?.includes("WHERE url=? AND status IN ('indexed','failed')")),"refresh must requeue only the seed URL");
assert.ok(!crawlerQueries.some(x=>x.sql?.includes("WHERE host=? AND status='indexed'")),"refresh must not reset every indexed page on a host");

const searchDb={
 prepare(sql){return{first:async()=>({n:1}),bind(){return{
  all:async()=>sql.startsWith("SELECT p.url,p.host,p.title")?{results:[{url:"https://example.org/page",host:"example.org",title:"Example Search Result",description:"Example description",excerpt:"Indexed evidence",indexed_at:1234}]}:{results:[]},
  first:async()=>({n:1})
 }}}}
};
const searchRequest=new Request("https://lifelink-api.example/api/search",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({query:"example search",ai:true,limit:10})});
const searchResponse=await handleLifeLinkSearchRequest(searchRequest,{LIFELINK_SEARCH_DB:searchDb,MY_RATE_LIMITER:{limit:async()=>({success:true})},OPENROUTER_API_KEY:"configured"},new URL(searchRequest.url),{
 verifyUser:async()=>({id:"test-user"}),
 json:(data,status=200)=>new Response(JSON.stringify(data),{status,headers:{"Content-Type":"application/json"}}),
 answerWithFreeAI:async()=>"A source-grounded answer [1]."
});
const searchPayload=await searchResponse.json();
assert.equal(searchPayload.text,"A source-grounded answer [1].","legacy LifeLink AI callers must keep receiving text");
assert.equal(searchPayload.sources[0].url,"https://example.org/page","legacy LifeLink AI callers must keep receiving sources");
assert.equal(searchPayload.answer,searchPayload.text,"new Search clients and legacy AI callers must share the same answer");
console.log("LifeLink Search core tests passed.");
const shell=fs.readFileSync(new URL("../index.html",import.meta.url),"utf8");
assert.ok(shell.includes("id:'lifelink:search'"),"LifeLink Search must be a built-in My Apps tile");
assert.ok(shell.includes("https://rhaque300.github.io/LifeLink/search.html"),"the built-in tile must open the standalone Search app");
const page=fs.readFileSync(new URL("../search.html",import.meta.url),"utf8");
assert.ok(page.includes("YOUR INDEPENDENT WEB INDEX"),"Search must communicate its independent-index identity");
assert.ok(page.includes("LIFELINK SYNTHESIS"),"Search must provide a distinct source-grounded AI synthesis surface");
assert.doesNotMatch(page,/A search engine that grows from public websites|Start with a question\. LifeLink will search|Independent index · Transparent coverage · No ad-ranked placements|LifeLink Search only returns pages it has actually indexed/,
  'standalone Search must not render muted explanatory helper copy');
assert.doesNotMatch(page,/LifeLink will crawl public HTML pages on this domain|Contributions may become searchable by other LifeLink users|Generated from indexed excerpts\. Check original sources before relying on important information/,
  'Search must not render additional muted contribution or synthesis explanations');
assert.ok(page.includes('id="seed-status"') && page.includes('Search results'),
  'the Search contribution feedback and results view must remain functional');
assert.match(page,/Contribute publicly/,'public source submission must remain explicit after removing the explanation block');
const inlineScripts=page.split("<script>").slice(1).map(chunk=>chunk.split("</script>")[0]).filter(source=>source.trim());
for(let i=0;i<inlineScripts.length;i++)new vm.Script(inlineScripts[i],{filename:"search.html inline script "+(i+1)});

const integrations=fs.readFileSync(new URL("../lifelink-integrations.js",import.meta.url),"utf8");
assert.ok(integrations.includes("lifelink.app-settings.v1"),"the main LifeLink app must persist its active appearance for standalone apps");
assert.ok(integrations.includes("lifelink.app-settings"),"the main LifeLink app must broadcast appearance changes live");
assert.ok(integrations.includes("MutationObserver"),"appearance changes must be propagated automatically when app settings change");
assert.ok(!integrations.includes("if (event.key === key) publish()"),"a second app tab must not overwrite newer shared settings with its stale appearance");
assert.ok(page.includes("event.origin!==location.origin"),"Search must reject cross-origin appearance messages");
assert.ok(page.includes("applyAppSettings"),"LifeLink Search must consume the shared app appearance settings");
assert.ok(page.includes("new BroadcastChannel(CHANNEL_NAME)"),"LifeLink Search must update while it is open when app settings change");
assert.ok(page.includes('data-theme=dark'),"Search must use the LifeLink dark appearance tokens");
assert.ok(page.includes('Plus Jakarta Sans'),"Search must use LifeLink's application typography");

for (const token of ['--ll-accent','--ll-blur','--ll-ink','--ll-muted','--ll-glass','--ll-glass-border']) {
  assert.ok(page.includes(token), 'Search must map the LifeLink app setting ' + token);
}
