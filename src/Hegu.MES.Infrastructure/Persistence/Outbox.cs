namespace Hegu.MES.Infrastructure;

// PostgreSQL only delivers NOTIFY at commit. Both the marker and notification
// roll back together on a crash. Subscribers reload canonical state after reconnect.
static class Outbox
{
    public static Task<int> Publish(Db db) => db.Exec("""
        with pending as (
            select operation,kind from domain_outbox where published is null
            order by created,operation,kind limit 100 for update skip locked
        ), sent as (
            update domain_outbox d set published=clock_timestamp() from pending p
            where d.operation=p.operation and d.kind=p.kind returning d.operation,d.kind
        )
        select pg_notify('hegu_domain',json_build_array(current_schema(),operation,kind)::text) from sent
        """);
}
