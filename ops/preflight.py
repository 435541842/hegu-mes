#!/usr/bin/env python3
"""Compare cutover snapshots of one MES factory. Never export business rows."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys

# Server-side order follows unique keys, independent of the cluster's locale.
TABLES = dict.fromkeys("materials products lots orders batches purchase_orders".split(), 'code collate "C"')
TABLES.update(dict.fromkeys("allocations grants events inspections printjobs shipments".split(), 'id collate "C"'))
TABLES.update(lines="id", incoming_lots='lot collate "C"', wip_lots='batch collate "C"',
              ebr_versions='batch collate "C",version', erp_messages="seq", launch_history="seq",
              ops_alerts="id", ops_alert_events="alert,revision", rollout_incidents="alert,event",
              rollout_notices="id", industry_profiles="rehearsal,revision", measure_policies="material,revision", weighings="operation",
              process_versions="operation", process_bindings="batch", process_records="operation",
              lab_standards="operation", lab_samples="operation", lab_events="operation",
              industry_versions="operation", industry_batches="batch", industry_logs="operation",
              bulk_lots="source", bulk_uses="batch", bulk_moves="operation")


def capture(plant):
    if not re.fullmatch(r'public|plant_[a-f0-9]{32}', plant):
        raise ValueError("无效工厂 schema")
    if not os.environ.get("PGDATABASE"):
        raise ValueError("请明确设置 PGDATABASE 和目标连接")
    statements = [r"""
begin isolation level repeatable read read only;
set local search_path to pg_catalog, :"plant";
set local timezone to 'UTC';
set local datestyle to 'ISO, YMD';
set local bytea_output to 'hex';
set local intervalstyle to 'iso_8601';
set local lock_timeout to '5s';
select json_build_object('site',site,'schema', (select max(version) from schema_migrations))
from group_identity;
"""]
    for table, key in TABLES.items():
        statements.append(f"""\\echo {table}
copy (select encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex')
 from "{table}" t order by {key}) to stdout;""")
    statements.append("commit;")
    # Only fixed-width row hashes cross the connection. Memory is bounded by the number of tables.
    cmd = ["psql", "-XAtqw", "-v", "ON_ERROR_STOP=1", "-v", "plant="+plant, "-f", "-"]
    with subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          env={**os.environ, "PGCLIENTENCODING": "UTF8"}) as proc:
        try:
            proc.stdin.write(("\n".join(statements)+"\n").encode())
            proc.stdin.close()
            meta = json.loads(proc.stdout.readline())
            if not meta["site"] or meta["schema"] != 61:
                raise ValueError("工厂标识或迁移版本不符")
            counts, digests = {}, {}
            table = None
            for raw in proc.stdout:
                row = raw.rstrip(b"\r\n")
                if len(row) != 64:
                    table = row.decode("ascii")
                    if table not in TABLES or table in counts:
                        raise ValueError("结果分段异常")
                    counts[table], digests[table] = 0, hashlib.sha256()
                elif table and re.fullmatch(b"[a-f0-9]{64}", row):
                    counts[table] += 1
                    digests[table].update(bytes.fromhex(row.decode("ascii")))
                else:
                    raise ValueError("校验行异常")
            if proc.wait() or list(counts) != list(TABLES):
                raise ValueError("查询失败或结果不完整")
        except BaseException:
            proc.kill()
            raise
    return dict(format=1, plant=plant, **meta, tables={
        name: {"rows": counts[name], "sha256": digests[name].hexdigest()} for name in TABLES})


def main():
    parser = argparse.ArgumentParser(description="单厂上线核账，同一 MES 版本源库和目标库逐表比较")
    parser.add_argument("mode", choices=["capture", "verify"])
    parser.add_argument("file", type=Path)
    parser.add_argument("--plant", default="public")
    args = parser.parse_args()
    previous = json.loads(args.file.read_bytes()) if args.mode == "verify" else None
    snapshot = capture(args.plant)
    if args.mode == "capture":
        with args.file.open("x", encoding="utf-8") as output:
            json.dump(snapshot, output, ensure_ascii=False, indent=2)
            output.write("\n")
    elif previous != snapshot:
        if not isinstance(previous, dict) or not isinstance(previous.get("tables"), dict):
            raise ValueError("核账基线格式无效")
        diff = [k for k, data in snapshot["tables"].items() if previous["tables"].get(k) != data]
        print("核账失败", "、".join(diff) or "工厂、版本或清单不一致", file=sys.stderr)
        return 1
    print("核账基线已生成" if args.mode == "capture" else "源库与目标库一致",
          len(TABLES), "表", sum(t["rows"] for t in snapshot["tables"].values()), "行")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (ValueError, KeyError, OSError, TypeError) as error:
        print("核账中止", error, file=sys.stderr)
        sys.exit(2)
