-- Context is server-generated, optional and outside the transfer's idempotency signature.
alter table transfers add column traceparent varchar(55);

-- Sampling and retention must never advance business cursors.
create table ops_samples (
    instance uuid not null,
    sampled_at timestamptz not null default clock_timestamp(),
    summary jsonb not null,
    primary key (instance,sampled_at)
);
create index ops_samples_age on ops_samples(sampled_at);
