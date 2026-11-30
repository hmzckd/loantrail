CREATE SCHEMA privacy;

CREATE TABLE privacy.data_keys (
    stream_id  uuid        PRIMARY KEY,
    key        bytea       NOT NULL,
    created_at timestamptz NOT NULL
);

CREATE TABLE privacy.applicant_index (
    national_id_hash bytea NOT NULL,
    stream_id        uuid  NOT NULL,
    PRIMARY KEY (national_id_hash, stream_id)
);
