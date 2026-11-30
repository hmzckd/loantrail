CREATE TABLE read.projection_generations (
    projection   text        NOT NULL,
    generation   int         NOT NULL,
    status       text        NOT NULL CHECK (status IN ('active', 'building')),
    created_at   timestamptz NOT NULL,
    activated_at timestamptz,
    PRIMARY KEY (projection, generation)
);

CREATE UNIQUE INDEX projection_generations_one_per_status
    ON read.projection_generations (projection, status);

ALTER TABLE read.application_summaries RENAME TO application_summaries_1;
ALTER INDEX read.application_summaries_status_updated_at RENAME TO application_summaries_1_status_updated_at;
CREATE VIEW read.application_summaries AS SELECT * FROM read.application_summaries_1;

UPDATE read.checkpoints SET subscription = 'application-summaries/1' WHERE subscription = 'application-summaries';

INSERT INTO read.projection_generations (projection, generation, status, created_at, activated_at)
VALUES ('application-summaries', 1, 'active', now(), now());
