#!/usr/bin/env python3
"""Estimate upper bounds on a single writable PostgreSQL host, without credentials."""
import argparse
import json


def calculate(api_nodes, workers, slots, max_connections, reserved, other, spare,
              api_pool, scan_concurrency, scan_reserve=None, erp=False):
    if not (api_nodes >= 1 and workers >= 1 and 1 <= slots <= 4 and
            max_connections > reserved >= 0 and min(other, spare) >= 0 and
            2 <= api_pool <= 1024 and 1 <= scan_concurrency <= 512):
        raise ValueError("请检查节点数、连接预算、任务并发和扫码参数")
    keep = max(1, api_pool // 4) if scan_reserve is None else scan_reserve
    if not 1 <= keep < api_pool:
        raise ValueError("扫码预留必须小于 API 主池上限且至少为 1")
    # API transfer pool + independent transfers and shared short jobs per Worker.
    task_pool = 3 * slots + 3
    aux = task_pool * (api_nodes + workers * (2 + int(erp)))
    available = max_connections - reserved - other - spare - aux
    per_node = max(0, min(1024, available // api_nodes))
    balance = available - api_nodes * api_pool
    return dict(apiNodes=api_nodes, workers=workers, perTaskPool=task_pool,
                auxiliaryPoolsTotal=aux, apiPool=api_pool, scanReserve=keep,
                scansPerApi=min(scan_concurrency, api_pool - keep),
                safeApiCeiling=per_node, unassigned=balance, fits=balance >= 0)


def main():
    p = argparse.ArgumentParser(description="主库每台主机的连接预算，按故障切换后所有进程同时连接计算")
    for name in ("api-nodes", "workers", "max-connections", "reserved", "other", "spare", "api-pool"):
        p.add_argument("--" + name, type=int, required=True)
    p.add_argument("--slots", type=int, default=2, help="MES_WORKERS")
    p.add_argument("--scan-concurrency", type=int, default=48)
    p.add_argument("--scan-reserve", type=int)
    p.add_argument("--erp", action="store_true", help="Worker 启用 ERP 推送")
    try:
        result = calculate(**vars(p.parse_args()))
    except ValueError as e:
        p.error(str(e))
    print(json.dumps(result, indent=2))
    return 0 if result["fits"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
