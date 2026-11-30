INSERT INTO events.events (stream_id, version, event_id, event_type, schema_version, data, metadata, recorded_at)
SELECT id,
       1,
       gen_random_uuid(),
       'ApplicationStarted',
       1,
       jsonb_build_object(
           'applicationId', id,
           'applicant', jsonb_build_object(
               'fullName', 'Demo Applicant ' || n,
               'nationalId', '10000000146',
               'email', 'demo' || n || '@example.com',
               'monthlyIncome', 60000),
           'amount', 10000 + (n % 100) * 1000,
           'termMonths', 12),
       jsonb_build_object('actor', 'seed', 'correlationId', 'seed-' || n, 'causationId', null),
       now()
FROM (SELECT gen_random_uuid() AS id, n FROM generate_series(1, 20000) AS n) AS seed;
