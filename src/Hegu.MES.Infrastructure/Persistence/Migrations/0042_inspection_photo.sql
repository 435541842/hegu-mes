-- Protect submitted evidence in the original inspection row. Older rows remain readable.
create function verify_inspection_photo() returns trigger language plpgsql as $$
declare evidence jsonb := new.details->'photoEvidence';
begin
  if new.photo is null then
    if evidence is not null or new.kind in ('清场','首袋喷码') then
      raise exception 'inspection photo missing';
    end if;
  elsif octet_length(new.photo) not between 128 and 2250000
     or evidence->>'sha256' is distinct from encode(sha256(new.photo),'hex')
     or (evidence->>'bytes')::int is distinct from octet_length(new.photo)
     or coalesce((evidence->>'width')::int,0) not between 1 and 4096
     or coalesce((evidence->>'height')::int,0) not between 1 and 4096
     or (evidence->>'width')::int * (evidence->>'height')::int > 4194304 then
    raise exception 'inspection photo evidence mismatch';
  end if;
  return new;
end $$;
create trigger inspection_photo_integrity before insert on inspections
  for each row execute function verify_inspection_photo();
create trigger inspection_readonly before update or delete on inspections
  for each row execute function preserve_audit();
create trigger inspection_keep before truncate on inspections
  for each statement execute function preserve_audit();
