CREATE TABLE IF NOT EXISTS lifelink_search_seeds(id INTEGER PRIMARY KEY AUTOINCREMENT,url TEXT NOT NULL,host TEXT NOT NULL UNIQUE,added_by TEXT NOT NULL,active INTEGER NOT NULL DEFAULT 1 CHECK(active IN(0,1)),created_at INTEGER NOT NULL,last_crawled_at INTEGER);
CREATE TABLE IF NOT EXISTS lifelink_search_queue(id INTEGER PRIMARY KEY AUTOINCREMENT,url TEXT NOT NULL UNIQUE,host TEXT NOT NULL,depth INTEGER NOT NULL DEFAULT 0 CHECK(depth BETWEEN 0 AND 2),attempts INTEGER NOT NULL DEFAULT 0,available_at INTEGER NOT NULL,status TEXT NOT NULL DEFAULT 'queued' CHECK(status IN('queued','indexed','failed')),last_error TEXT);
CREATE INDEX IF NOT EXISTS lifelink_search_queue_due ON lifelink_search_queue(status,available_at,depth,id);
CREATE TABLE IF NOT EXISTS lifelink_search_pages(id INTEGER PRIMARY KEY AUTOINCREMENT,url TEXT NOT NULL UNIQUE,host TEXT NOT NULL,title TEXT NOT NULL,description TEXT NOT NULL DEFAULT '',body TEXT NOT NULL DEFAULT '',indexed_at INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS lifelink_search_pages_host ON lifelink_search_pages(host);
CREATE VIRTUAL TABLE IF NOT EXISTS lifelink_search_fts USING fts5(page_id UNINDEXED,title,description,body,tokenize='unicode61 remove_diacritics 2');
-- Curated public-interest starter sources; robots.txt remains authoritative.
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://developer.mozilla.org/','developer.mozilla.org','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://docs.python.org/','docs.python.org','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://www.nasa.gov/','www.nasa.gov','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://www.nist.gov/','www.nist.gov','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://www.who.int/','www.who.int','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://www.noaa.gov/','www.noaa.gov','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://www.loc.gov/','www.loc.gov','lifelink-curated',1,unixepoch()*1000);
INSERT OR IGNORE INTO lifelink_search_seeds(url,host,added_by,active,created_at) VALUES('https://www.un.org/','www.un.org','lifelink-curated',1,unixepoch()*1000);
