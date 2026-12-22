-- Prior plans only had a root decision. NULL preserves their original matched flag.
alter table auto_runs add column route text check (route ~ '^[YN]{1,3}$');
create table ext_relations(
    child text primary key references ext_entries(number),
    parent text not null references ext_entries(number),
    check (child<>parent)
);
create index ext_children on ext_relations(parent);
create trigger ext_relation_guard before update or delete or truncate on ext_relations
 for each statement execute function audit_immutable();

