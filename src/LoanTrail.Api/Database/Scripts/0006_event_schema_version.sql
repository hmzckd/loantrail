ALTER TABLE events.events ADD COLUMN schema_version int NOT NULL DEFAULT 1;

ALTER TABLE events.events ALTER COLUMN schema_version DROP DEFAULT;
