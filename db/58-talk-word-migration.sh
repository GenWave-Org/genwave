#!/bin/bash
# 58-talk-word-migration.sh — idempotent in-place upgrade for existing DBs.
# F221 (STORY-581; PLAN T826): station.talk_word (the owner's changes to the overused-words list). Mirrored in db/06
# (fresh installs); this script is the upgrade path. It never seeds the shipped entries, so running it again keeps
# every removal.
set -euo pipefail

: "${POSTGRES_USER:?POSTGRES_USER must be set}" "${POSTGRES_DB:?POSTGRES_DB must be set}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-'SQL'
	set role station_svc;
	set search_path = station;

	-- begin f221-talk-word
	-- F221 (STORY-581; PLAN T826): the owner's changes to the overused-words list. Only changes are stored: a row says
	-- the owner added an entry (listed) or removed a shipped one (not listed); the shipped list is never seeded here, so
	-- an entry shipped in a later release appears and a removed one stays removed. Mirrored verbatim between db/06 and
	-- db/58 (a spec pins the text equal).
	CREATE TABLE IF NOT EXISTS station.talk_word (
	  entry      text        PRIMARY KEY CHECK (entry = btrim(entry) AND char_length(entry) BETWEEN 1 AND 60),
	  listed     boolean     NOT NULL,   -- true = the owner added it; false = the owner removed a shipped entry
	  changed_at timestamptz NOT NULL DEFAULT now()
	);  -- no row = the shipped list decides
	-- end f221-talk-word
	SQL
