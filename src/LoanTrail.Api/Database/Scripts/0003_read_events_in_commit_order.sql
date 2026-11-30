ALTER TABLE events.events
    ADD COLUMN transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id();

CREATE INDEX events_transaction_id_position ON events.events (transaction_id, position);

ALTER TABLE read.checkpoints
    ADD COLUMN transaction_id xid8 NOT NULL DEFAULT '0';

UPDATE read.checkpoints SET transaction_id = pg_current_xact_id();
