ALTER TABLE read.application_summaries
    ADD COLUMN credit_score    int,
    ADD COLUMN approved_amount numeric(14, 2);

CREATE TABLE read.notifications (
    event_id       uuid        PRIMARY KEY,
    application_id uuid        NOT NULL,
    kind           text        NOT NULL,
    sent_at        timestamptz NOT NULL
);
