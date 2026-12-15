#!/bin/bash
# 57-original-year-migration.sh — idempotent in-place upgrade for existing DBs.
# gh-#1172: adds library.media.original_year (the year of the first release, looked up from MusicBrainz) and
# original_year_lookup_at (stamped on every completed lookup; null original_year = a miss). The tagged `year`
# is often a reissue year, so the talk rules accept the original year too. Mirrored in db/01 (fresh installs);
# this script is the upgrade path. Safe to run multiple times (ADD COLUMN IF NOT EXISTS).
set -euo pipefail

: "${POSTGRES_USER:?POSTGRES_USER must be set}" "${POSTGRES_DB:?POSTGRES_DB must be set}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-'SQL'
	set role library_svc;
	set search_path = library;

	alter table library.media
	  add column if not exists original_year integer,
	  add column if not exists original_year_lookup_at timestamptz;
SQL
