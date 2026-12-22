-- Restrict operational scans to outstanding rows. Rehearse the index build offline.
create index ops_print_attention on printjobs(at) where state in ('待恢复','待核实');
create index ops_po_outstanding on purchase_orders(due) where status in ('已批准','部分到货');
create index mdm_recent_results on mdm_decisions(decided desc,id);
create index mdm_my_requests on mdm_requests(actor,id);
