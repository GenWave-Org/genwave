#!/bin/bash
# 56-retired-talk-mode-migration.sh — idempotent in-place upgrade for existing DBs.
# T809 removed the old talk path, and with it the TalkRules:Mode setting: talk always runs through the rules
# (SPEC F220). A station that saved the setting from Settings still has its row in station.settings. Nothing
# reads it, and the settings API no longer serves it (Story809), so this script deletes the orphan row.
# Older talk_check rows with mode 'shadow' and a legacy_outcome stay: they are read-only history.
# Safe to run multiple times (a delete of a row that is already gone does nothing).
set -euo pipefail

: "${POSTGRES_USER:?POSTGRES_USER must be set}" "${POSTGRES_DB:?POSTGRES_DB must be set}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-'SQL'
	set role station_svc;
	set search_path = station;

	delete from station.settings where key = 'TalkRules:Mode';
SQL
