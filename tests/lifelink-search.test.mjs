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
const searchUi=fs.readFileSync(new URL("../lifelink-search-ui.js",import.meta.url),"utf8");
const redirect=fs.readFileSync(new URL("../search.html",import.meta.url),"utf8");
const integrations=fs.readFileSync(new URL("../lifelink-integrations.js",import.meta.url),"utf8");
const serviceWorker=fs.readFileSync(new URL("../service-worker.js",import.meta.url),"utf8");
assert.ok(shell.includes('id="app-header"') && shell.includes('id="dock"') && shell.includes('id="island"'),
  "Search must be rendered inside LifeLink\'s real shared application shell");
assert.ok(shell.includes("search:()=>") && shell.includes('id="lifelink-search-app"'),
  "Search must be a native LifeLink SPA route, not a separately styled page");
const searchTileAction="if(String(i)===\'lifelink:search\'){location.hash=\'#/search\';return}";
assert.equal(shell.split(searchTileAction).length-1,2,
  "both Search tile launch actions must navigate to the native Search route");
assert.ok(shell.includes("if(rt===\'search\')window.LifeLinkSearchUI?.mount();"),
  "the Search interface must mount after the existing LifeLink router renders it");
assert.ok(shell.includes('<script src="./lifelink-search-ui.js"></script>'),
  "the Search behaviour module must load with the main LifeLink application");
assert.ok(shell.includes("url:\'https://rhaque300.github.io/LifeLink/index.html#/search\'"),
  "the built-in Search tile must point to the main LifeLink app route");

assert.ok(redirect.includes("./index.html#/search"),
  "legacy search.html links must redirect into the real LifeLink app shell");
assert.ok(!redirect.includes("YOUR INDEPENDENT WEB INDEX") && !redirect.includes(":root{font-family:Inter"),
  "search.html must no longer ship a separately styled interface");

new vm.Script(searchUi,{filename:"lifelink-search-ui.js"});
assert.ok(searchUi.includes("ensureSupabaseClient()") && searchUi.includes("typeof supabaseClient !== \'undefined\' ? supabaseClient : null") && searchUi.includes("client.auth.getSession()"),
  "Search must reuse the existing LifeLink authenticated Supabase session");
assert.ok(!searchUi.includes("createClient("),
  "Search must not create a second Supabase client or separate auth state");
for (const endpoint of ["/api/search/status","/api/search","/api/search/seeds"]) {
  assert.ok(searchUi.includes(endpoint), "the native Search UI must retain the real API endpoint " + endpoint);
}
assert.ok(searchUi.includes("{ query: value, ai: true, limit: 12 }"),
  "Search must send the entered query to the independent full-text search API");
assert.ok(searchUi.includes("No indexed pages matched yet") &&
  !searchUi.includes("The crawler must index public pages before searches can return results"),
  "Search must retain a concise no-results state without the explanatory paragraph");
assert.ok(!integrations.includes("lifelink.app-settings.v1"),
  "the obsolete separate-settings bridge must be removed because Search now shares the actual LifeLink document and preferences");
assert.ok(serviceWorker.includes('new URL("lifelink-search-ui.js", APP_BASE).href'),
  "the native Search behaviour module must be included in the offline application shell");

assert.doesNotMatch(searchUi,/The independent index is connected and has .* active public sources|Coverage is limited to pages LifeLink has actually crawled|AI answers use indexed excerpts only\. Check the original sources/,
  "the native Search UI must not render muted coverage or answer footnotes");

assert.doesNotMatch(shell,/Discover the open web through LifeLink's independent index|Search results are grounded in pages LifeLink has actually indexed|LifeLink may crawl public HTML pages|Grounded in indexed source excerpts|Start with a question\. LifeLink searches pages it has actually indexed/,
  "the native Search page must not render grey explanatory descriptions");
assert.ok(shell.includes('No indexed pages matched yet') && shell.includes('Pages indexed') && shell.includes('Public sources'),
  "Search must retain concise empty-result and index-count labels");
assert.ok(!shell.includes('id="lks-index-note"') && !shell.includes('id="lks-answer-note"'),
  "Search must not render empty helper-note containers");

assert.doesNotMatch(shell,/Discover the open web through LifeLink's independent index|Search results are grounded in pages LifeLink has actually indexed|LifeLink may crawl public HTML pages|Grounded in indexed source excerpts|Start with a question\. LifeLink searches pages it has actually indexed/,
  "the native Search page must not render grey explanatory descriptions");
assert.ok(shell.includes('No indexed pages matched yet') && shell.includes('Pages indexed') && shell.includes('Public sources'),
  "Search must retain concise empty-result and index-count labels");
assert.ok(!shell.includes('id="lks-index-note"') && !shell.includes('id="lks-answer-note"'),
  "Search must not render empty helper-note containers");
assert.ok(searchUi.includes("Index connected") && searchUi.includes("Index unavailable") && searchUi.includes("AI answer unavailable"),
  "Search must retain concise runtime and error statuses");
