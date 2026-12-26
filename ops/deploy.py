#!/usr/bin/env python3
"""Verify a trusted release, prepare a new directory, optionally activate on a drained Linux node."""
import argparse
import base64
import fcntl
import hashlib
import io
import json
import os
from pathlib import Path
import re
import subprocess
import tarfile
import tempfile
import time
from urllib.parse import urlsplit

VERSION = "8.1.0"
SERVICES = ("mes.service", "mes-worker.service")
APPROVER = Path("/etc/mes/release-approver.pem")
RELEASE_STEPS = ("source dependencies web package pda ha postgres dotnet weighing process lab engine bulk-stock business concurrency observability "
                 "identity notifications alerts lifecycle freeze line-cases production-board andon eam sop ebr "
                 "pilot workspace-load stop-db").split()


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def checksum(data):
    return hashlib.sha256(data).hexdigest()


BUSINESS_TABLES = set(("materials products lots orders batches purchase_orders allocations grants events "
                       "inspections printjobs shipments lines incoming_lots wip_lots ebr_versions "
                       "erp_messages launch_history ops_alerts ops_alert_events rollout_incidents rollout_notices industry_profiles measure_policies weighings process_versions process_bindings process_records lab_standards lab_samples lab_events industry_versions industry_batches industry_logs bulk_lots bulk_uses bulk_moves").split())


def validate_report(report, digest, schema):
    require(report.get("pilot") == dict(line=1, feeds=2, confirmed=10, eligible=True,
            inspected=True, released=True, labRejected=True), "缺少单线试运行或隔离环境拦截证据")
    require(report.get("expansion") == dict(line=1, fullSigned=True, shifts=0, admitted=False,
            deniedWithoutShift=True, revisionUnchanged=True), "缺少未完班扩线拦截证据")
    require(report.get("rollout")==dict(demo=True,pilot=1,waves=2,independent=True,reconciled=True,shiftPause=True,renewed=True,accepted=9,
            partialRollback=10,waveRollback=[10,11],remaining=[9],final=[]),"缺少分批放线及回退证据")
    require(report.get("rolloutRisk") == dict(demo=True,syntheticClock=True,backgroundScan=True,line=10,wave=1,oneCase=True,
                  first=[0,"admin"],escalation=[10,30],firstCycle=2,secondCycle=4,
                  independentReview=True,policyCancelled=True,loopback=True,unchangedScope=True), "缺少灰度风险升级证据")
    require(report.get("rolloutReview") == dict(demo=True,cycles=3,closed=2,repeated=1,reopened=1,returned=1,
                      firstTwo=dict(broadcast=1,deliveries=6,missing=1),cursor=True,roleChecked=True),
            "缺少灰度风险复盘及整改证据")
    require(report.get("industry") == dict(demo=True,factories=2,templates=3,revision=8,production="food",
                      target="cosmetics",isolated=True,independent=True,restored=True,conflict=True,idempotent=True),
            "缺少行业方案隔离与复核证据")
    balances = report.get("reconciliation")
    require(isinstance(balances, dict) and balances.keys() == BUSINESS_TABLES
            and all(type(v) is int and v >= 0 for v in balances.values())
            and all(balances[k] > 0 for k in ("events", "lots", "batches", "launch_history", "industry_profiles", "measure_policies", "weighings", "process_versions", "process_bindings", "process_records",
                                          "lab_standards", "lab_samples", "lab_events", "industry_versions")),
            "缺少完整的隔离恢复核账记录")
    require(report["version"] == VERSION and report["mode"] == "release" and report["status"] == "passed"
            and report["schema"] == checksum(schema) and report["recoveryRows"] > 0
            and report["artifacts"]["hegu-mes-" + VERSION + ".tar.gz"] == digest
            and [(s["name"], s["status"]) for s in report["steps"]] == [(s, "passed") for s in RELEASE_STEPS],
            "发布清单版本、迁移、摘要或必要步骤不符")
    scan = report["scan"]
    latency = scan["latency"]
    require(scan["verdict"] == "within-target" and scan["errors"] == 0 and scan["clients"] == 30
            and scan["seconds"] == 30 and scan["expected"] == latency["samples"] == 900
            and scan["retries"] == 90 and 0 <= latency["p95Ms"] <= 350
            and latency["p95Ms"] <= latency["p99Ms"] <= 700, "扫码基线未通过")


def approval_bytes(payload):
    return json.dumps(payload, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()


def verify_approval(path, digest, schema, urls):
    require(path and path.is_file() and path.stat().st_size <= 131072, "缺少有效发布审批")
    document = json.loads(path.read_bytes())
    payload = document["payload"]
    with tempfile.TemporaryDirectory() as folder:
        signature = Path(folder) / "signature"
        signature.write_bytes(base64.b64decode(document["signature"], validate=True))
        result = subprocess.run(["openssl", "dgst", "-sha256", "-verify", str(APPROVER),
                                 "-signature", str(signature)], input=approval_bytes(payload),
                                capture_output=True, timeout=10)
    require(result.returncode == 0, "发布审批签名无效")
    require(payload["purpose"] == "hegu-mes-activate-v1" and payload["urls"] == urls
            and re.fullmatch(r"[A-Za-z0-9_-]{1,64}", payload["ticket"])
            and payload["issued"] <= time.time() < payload["expires"] <= payload["issued"] + 86400,
            "工单、目标入口或授权时间不符")
    validate_report(payload["report"], digest, schema)
    print("审批核验通过", payload["ticket"], digest, flush=True)


def contents(path, digest):
    with path.open("rb") as src:
        raw = src.read(128 * 1024**2 + 1)
    require(len(raw) <= 128 * 1024**2 and checksum(raw) == digest, "发布包大小或外部 SHA256 不符")
    files = {}
    total = 0
    with tarfile.open(fileobj=io.BytesIO(raw), mode="r:gz") as tar:
        for m in tar:
            if m.isdir():
                continue
            name = m.name.removeprefix("./")
            total += m.size
            require(m.isfile() and 0 <= m.size and total < 512 * 1024**2 and
                    name not in files and name and not name.startswith("/") and
                    all(p not in ("", ".", "..") for p in name.split("/")), "包内存在非法路径、链接或重复文件")
            files[name] = tar.extractfile(m).read()
    expected = {}
    for line in files["SHA256"].decode().splitlines():
        sha, name = line.split("  ./", 1)
        require(name not in expected, "重复清单条目")
        expected[name] = sha
    require(expected == {k: checksum(v) for k, v in files.items() if k != "SHA256"}, "内部文件校验失败")
    for folder, component in (("", "Api"), ("worker/", "Worker")):
        stem = "Hegu.MES." + component
        libs = json.loads(files[folder + stem + ".deps.json"])["libraries"]
        require(stem + "/" + VERSION in libs and folder + stem + ".dll" in files, "服务版本不符")
    require({"wwwroot/index.html", "ops/check-entry.sh", "ops/check-pilot.sh", "ops/mes-pilot-check.service",
             "ops/sign-pda.sh", "wwwroot/sw.js", "SCHEMA256"} <= files.keys(), "前端或检查脚本缺失")
    return files


def prepare(root, files, digest):
    destination = root / (VERSION + "-" + digest[:16])
    require(not destination.is_symlink(), "目标不能是链接")
    if not destination.exists():
        with tempfile.TemporaryDirectory(dir=root) as staging:
            build = Path(staging) / "bundle"
            for name, body in files.items():
                target = build / name
                target.parent.mkdir(parents=True, exist_ok=True)
                with target.open("xb") as out:
                    out.write(body)
            build.rename(destination)
    require(destination.is_dir(), "发布目录无效")
    require(destination.stat().st_uid == os.geteuid() and not destination.stat().st_mode & 0o022,
            "暂存目录权限不安全")
    actual = set()
    for child in destination.rglob("*"):
        require(not child.is_symlink(), "发布目录含链接")
        require(child.stat().st_uid == os.geteuid() and not child.stat().st_mode & 0o022,
                "暂存目录内存在权限不安全的文件")
        if child.is_file():
            name = child.relative_to(destination).as_posix()
            require(name in files and child.read_bytes() == files[name], "已暂存的文件发生变化")
            actual.add(name)
        else:
            require(child.is_dir(), "发现非常规文件")
    require(actual == set(files), "暂存文件缺失")
    return destination


def switch(root, target):
    current = root / "current"
    require(not current.exists() or current.is_symlink(), "current 必须为符号链接")
    if current.is_symlink():
        print("原目录", os.readlink(current), flush=True)
    with tempfile.TemporaryDirectory(dir=root) as temporary:
        link = Path(temporary) / "current"
        link.symlink_to(target)
        os.replace(link, current)


def validate_urls(urls):
    endpoints = set()
    for url in urls:
        parsed = urlsplit(url)
        require(parsed.scheme == "https" and parsed.hostname and parsed.username is None
                and parsed.path in ("", "/") and not parsed.query and not parsed.fragment
                and not any(c.isspace() for c in url), "请提供不含路径和凭据的 HTTPS 入口")
        endpoints.add((parsed.hostname, parsed.port or 443))
    require(len(endpoints) == 2, "请提供两个独立的 HTTPS 入口")


def change(root, target, rollback):
    current = root / "current"
    prior = current.resolve() if current.is_symlink() else None
    record = root / ".previous.json"
    if rollback:
        require(record.is_file() and not record.is_symlink(), "缺少上次切换记录")
        saved = json.loads(record.read_text())
        require(prior and prior.parent == root and prior != target and
                saved == {"from": target.name, "to": prior.name}, "仅能回切本节点上一发布目录")
        require(re.fullmatch(re.escape(VERSION) + "-[0-9a-f]{16}", prior.name)
                and (prior / "SCHEMA256").read_bytes() == (target / "SCHEMA256").read_bytes(),
                "版本或数据库脚本不一致，禁止直接回切")
    if prior != target:
        with tempfile.TemporaryDirectory(dir=root) as folder:
            marker = Path(folder) / "previous"
            marker.write_text(json.dumps({"from": prior.name if not rollback and prior and prior.parent == root else None,
                                          "to": target.name}))
            os.replace(marker, record)
        switch(root, target)


def activate(root, target, urls, rollback=False, fallback=None):
    validate_urls(urls)
    for service in SERVICES:
        state = subprocess.check_output(["systemctl", "show", service, "-p", "ActiveState", "--value"], text=True)
        require(state.strip() == "inactive", "须先排空业务并停止两项服务")
    if fallback:
        require(not rollback and (root / "current").is_symlink()
                and (root / "current").resolve() == fallback and fallback != target
                and fallback.parent == root
                and re.fullmatch(re.escape(VERSION) + "-[0-9a-f]{16}", fallback.name)
                and (fallback / "SCHEMA256").read_bytes() == (target / "SCHEMA256").read_bytes(),
                "自动回切须指定当前运行的同版本、同迁移清单归档")
    change(root, target, rollback)
    try:
        subprocess.run(["systemctl", "start", *SERVICES], check=True, timeout=120)
        for _ in range(15):
            probe = subprocess.run(["bash", str(target / "ops/check-entry.sh"), *urls],
                                   env={**os.environ, "MES_CHECK_WORKER": "1"}, timeout=100)
            if probe.returncode == 0:
                for service in SERVICES:
                    subprocess.run(["systemctl", "is-active", "--quiet", service], check=True)
                print("本节点首次探测通过。请继续核对本厂验收项及备份。")
                return
            time.sleep(2)
        raise SystemExit("双入口或 Worker 检查失败")
    except BaseException as failure:
        print("启动未通过，尝试停服。保持隔离，核实服务和数据库版本后按恢复手册处置。", flush=True)
        subprocess.run(["systemctl", "stop", *reversed(SERVICES)], check=True, timeout=120)
        if fallback and not isinstance(failure, KeyboardInterrupt):
            print("尝试回切已验证的上一构建，重新检查服务与双入口", flush=True)
            activate(root, fallback, urls, rollback=True)
            raise SystemExit("新构建失败，上一构建已恢复。保持隔离，待人工核实后恢复流量") from failure
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("sha256")
    parser.add_argument("--root", type=Path, default=Path("/opt/mes"))
    parser.add_argument("--approval", type=Path, help="激活时须提供独立签发的审批文件")
    parser.add_argument("--fallback", nargs=2, metavar=("PREVIOUS_ARCHIVE", "SHA256"))
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--activate", nargs=2, metavar=("SITE_HTTPS", "REMOTE_HTTPS"))
    mode.add_argument("--rollback", nargs=2, metavar=("SITE_HTTPS", "REMOTE_HTTPS"),
                      help="使用上一份可信归档和摘要，回切相同版本及迁移清单的程序")
    args = parser.parse_args()
    require(re.fullmatch("[a-f0-9]{64}", args.sha256), "请提供可信发布渠道取得的 SHA256")
    root = args.root.resolve()
    urls = args.activate or args.rollback
    require(args.activate or not (args.approval or args.fallback), "审批和自动回切参数仅用于激活")
    if urls:
        require(os.geteuid() == 0 and root == Path("/opt/mes"), "激活仅限 Linux 正式目录和管理员")
        validate_urls(urls)
    os.umask(0o022)
    files = contents(args.archive, args.sha256)
    root.mkdir(parents=True, exist_ok=True)
    require(root.stat().st_uid == os.geteuid() and not root.stat().st_mode & 0o022, "发布目录须由当前账号所有且仅属主可写")
    with (root / ".deploy.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        if args.activate:
            verify_approval(args.approval, args.sha256, files["SCHEMA256"], urls)
        fallback = None
        if args.fallback:
            path, old_digest = args.fallback
            old_files = contents(Path(path), old_digest)
            fallback = prepare(root, old_files, old_digest)
        target = prepare(root, files, args.sha256)
        print("已验证并暂存", target, flush=True)
        if urls:
            activate(root, target, urls, rollback=bool(args.rollback), fallback=fallback)


if __name__ == "__main__":
    main()
