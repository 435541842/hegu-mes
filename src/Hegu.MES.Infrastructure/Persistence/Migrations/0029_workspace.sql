-- Login names may coincide across plants. Each plant has a separate schema.
create table workspace_preferences(
 login text not null, simulated boolean not null,
 revision integer not null check(revision>0),
 pins text[] not null check(cardinality(pins)<=8),
 density text not null check(density in ('standard','compact')),
 primary key(login,simulated)
);
