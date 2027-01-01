import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import {safePublicUrl,normaliseSeedUrl,buildFtsQuery,extractHtmlPage,robotsAllows,runLifeLinkSearchCrawler} from "../lifelink-search-worker.js";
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
assert.equal(robotsAllows("User-agent: *\\nDisallow: /private\\nAllow: /private/public","/private/a"),false);
assert.equal(robotsAllows("User-agent: *\\nDisallow: /private\\nAllow: /private/public","/private/public/x"),true);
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

console.log("LifeLink Search core tests passed.");
const shell=fs.readFileSync(new URL("../index.html",import.meta.url),"utf8");
assert.ok(shell.includes("id:'lifelink:search'"),"LifeLink Search must be a built-in My Apps tile");
assert.ok(shell.includes("https://rhaque300.github.io/LifeLink/search.html"),"the built-in tile must open the standalone Search app");
const page=fs.readFileSync(new URL("../search.html",import.meta.url),"utf8");
assert.ok(page.includes("YOUR INDEPENDENT WEB INDEX"),"Search must communicate its independent-index identity");
assert.ok(page.includes("LIFELINK SYNTHESIS"),"Search must provide a distinct source-grounded AI synthesis surface");
const inlineScripts=page.split("<script>").slice(1).map(chunk=>chunk.split("</script>")[0]).filter(source=>source.trim());
for(let i=0;i<inlineScripts.length;i++)new vm.Script(inlineScripts[i],{filename:"search.html inline script "+(i+1)});
