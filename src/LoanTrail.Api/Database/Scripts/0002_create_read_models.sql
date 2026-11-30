CREATE SCHEMA read;

CREATE TABLE read.checkpoints (
    subscription text        PRIMARY KEY,
    position     bigint      NOT NULL,
    updated_at   timestamptz NOT NULL
);

CREATE TABLE read.application_summaries (
    application_id uuid           PRIMARY KEY,
    applicant_name text,
    amount         numeric(14, 2) NOT NULL,
    term_months    int            NOT NULL,
    status         text           NOT NULL,
    version        int            NOT NULL,
    started_at     timestamptz    NOT NULL,
    updated_at     timestamptz    NOT NULL
);

CREATE INDEX application_summaries_status_updated_at
    ON read.application_summaries (status, updated_at DESC);
