create table erp_clients(
  code text primary key, name text not null, adapter text not null,
  scopes text[] not null, push boolean not null, enabled boolean not null default true,
  digest text not null unique, revision integer not null default 1, created timestamptz not null default now()
);
create table erp_heartbeat(
  client text primary key references erp_clients, seen timestamptz not null
);
create table erp_receipts(
  client text references erp_clients, topic text not null, reference text not null,
  body_hash text not null, operation text unique not null references events(id),
  result jsonb not null, created timestamptz not null default clock_timestamp(),
  primary key(client,topic,reference)
);
create index erp_received on erp_receipts(created desc);
create table erp_messages(
  seq bigint generated always as identity primary key,
  id uuid not null default gen_random_uuid() unique,
  client text not null references erp_clients, topic text not null, operation text not null references events(id) deferrable initially deferred,
  payload jsonb not null, created timestamptz not null default clock_timestamp(),
  status text not null default '待发送' check(status in ('待发送','发送中','待重试','已对账','有差异','待处理')),
  due timestamptz not null default clock_timestamp(), lease uuid, attempts int not null default 0,
  attempts_total int not null default 0, revision int not null default 1,
  remote text, evidence jsonb, reason text not null default '', changed timestamptz not null default clock_timestamp(),
  unique(client,operation,topic)
);
create index erp_due on erp_messages(client,due,seq) where status in ('待发送','发送中','待重试');
create index erp_unsettled on erp_messages(client,seq) where status<>'已对账';
create index erp_status on erp_messages(status,seq desc);
create unique index erp_partner_doc on erp_messages(client,topic,remote) where status='已对账';
create table erp_log(
  seq bigint generated always as identity primary key,
  client text not null, actor text not null, action text not null, reference text not null,
  result text not null, detail text not null, created timestamptz not null default clock_timestamp()
);
create index erp_client_log on erp_log(client,seq desc);
do $$
declare t text;
begin
 foreach t in array array['erp_receipts','erp_log'] loop
  execute format('create trigger protect_erp before update or delete on %I for each row execute function preserve_audit()',t);
  execute format('create trigger keep_erp before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;

-- Project only committed business facts. Never call the gateway from a warehouse transaction.
create function erp_queue() returns trigger language plpgsql as $$
declare topic_name text; doc jsonb; plant text;
begin
  topic_name=case
    when new.action in ('costClose','costReopen') then 'finance'
    when new.action='stock' then 'completion'
    when new.action='ship' then 'delivery'
    when new.action in ('poApprove','poCancel','poReject','poClose') then 'purchaseStatus'
    else 'inventory' end;
  if not exists(select 1 from erp_clients where topic_name=any(scopes)) then return new; end if;
  select site into plant from group_identity;
  if topic_name='finance' then
    select jsonb_build_object('voucher',voucher,'run',run,'period',period,'kind',kind,
      'reversalOf',reversal_of,'currency','CNY','amount',amount::text,'lines',lines) into strict doc
      from cost_journal where operation=new.id;
  else
    select jsonb_strip_nulls(jsonb_build_object('wo',new.wo,'batch',new.batch,'lot',new.lot,
        'material',coalesce(l.material,po.material),'unit',case when topic_name in ('completion','delivery') then '箱' else m.unit end,
        'product',o.product,'line',o.line,'qty',coalesce(po.qty,new.qty)::text,
        'po',new.result->>'po','sale',new.result->>'sale','slip',new.result->>'slip','status',new.result->>'status',
        'supplier',coalesce(l.supplier,po.supplier),'customer',s.customer,'zone',coalesce(l.zone,po.zone)))
      into doc from (select 1) base
      left join lots l on l.code=new.lot
      left join purchase_orders po on po.code=new.result->>'po' and topic_name='purchaseStatus'
      left join materials m on m.code=coalesce(l.material,po.material)
      left join orders o on o.code=new.wo
      left join shipments s on s.id=new.id;
  end if;
  insert into erp_messages(client,topic,operation,payload)
    select code,topic_name,new.id,doc||jsonb_build_object('factory',plant,'action',new.action,'at',new.at)
    from erp_clients where topic_name=any(scopes)
    on conflict (client,operation,topic) do nothing;
  return new;
end $$;
create trigger erp_export after update of result on events for each row
  when (new.action in ('issue','return','poReceive','stock','ship','costClose','costReopen',
     'poApprove','poCancel','poReject','poClose'))
  execute function erp_queue();
