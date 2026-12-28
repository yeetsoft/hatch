-- The columns Quartz 3.22 reads that an older `quartz` database lacks. A new one
-- gets them from containers/hatch-db/pginit.sql. The migrate step runs this
-- (Ef/QuartzColumns.cs); where it cannot, run it on the `quartz` database as a
-- role that owns the tables:
--
--   psql -d quartz -f quartz-columns.sql
--
-- Safe to run twice. The API runs each statement on its own, split at the
-- semicolons, so keep semicolons out of everything but statement ends.

-- An ALTER that waits for a lock blocks every query behind it, so give up early.
SET lock_timeout = '2s';

ALTER TABLE IF EXISTS qrtz_triggers
    ADD COLUMN IF NOT EXISTS misfire_orig_fire_time BIGINT NULL,
    ADD COLUMN IF NOT EXISTS execution_group TEXT NULL,
    ADD COLUMN IF NOT EXISTS preferred_node TEXT NULL,
    ADD COLUMN IF NOT EXISTS preferred_node_auto BOOL NOT NULL DEFAULT FALSE;

ALTER TABLE IF EXISTS qrtz_fired_triggers
    ADD COLUMN IF NOT EXISTS execution_group TEXT NULL;
