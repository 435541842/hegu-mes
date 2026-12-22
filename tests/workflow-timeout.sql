begin;
set local search_path to :"schema";
do $$
begin
 if current_schema !~ '^test_[0-9a-f]{32}$' then raise exception 'test schema only'; end if;
 begin
   delete from launch_history;
   raise exception 'launch was mutable';
 exception when others then if sqlerrm='launch was mutable' then raise;end if;
 end;
 update wf_cases set due=clock_timestamp()-interval '5 minutes' where title='移动审批验收' and status='待审批';
 if not found then raise exception 'test case missing'; end if;
 if (select count(*) from wf_cases where kind='采购' and status='已批准')<>1 then raise exception 'purchase status'; end if;
 if (select count(*) from ap_entries where reference='AP39')<>1 then raise exception 'payment duplication'; end if;
 if exists(select 1 from wf_history h left join wf_cases c using(ticket) where c.ticket is null) then raise exception 'missing case'; end if;
 begin
   update wf_history set note='非法改写';
   raise exception 'history was mutable';
 exception when others then if sqlerrm='history was mutable' then raise;end if;
 end;
 begin
   delete from wf_templates;
   raise exception 'template was mutable';
 exception when others then if sqlerrm='template was mutable' then raise;end if;
 end;
end $$;
commit;
