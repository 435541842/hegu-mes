#!/usr/bin/env python3
"""Run only on the reviewer's trusted host after checking the CI report and change ticket."""
import argparse
import base64
import json
from pathlib import Path
import re
import subprocess
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "ops"))
import deploy


def approve(candidate, expected, ticket, urls, key):
    deploy.validate_urls(urls)
    deploy.require(re.fullmatch(r"[A-Za-z0-9_-]{1,64}", ticket), "变更单号无效")
    report = json.loads((candidate/"release.json").read_bytes())
    archive = "hegu-mes-" + deploy.VERSION + ".tar.gz"
    files = deploy.contents(candidate/archive, expected)
    deploy.validate_report(report, expected, files["SCHEMA256"])
    for name, digest in report["artifacts"].items():
        deploy.require(Path(name).name == name and not (candidate/name).is_symlink()
                       and deploy.checksum((candidate/name).read_bytes()) == digest, "交付件被替换")
    now = int(time.time())
    payload = dict(purpose="hegu-mes-activate-v1", report=report, urls=urls, ticket=ticket,
                   issued=now, expires=now+86400)
    signature = subprocess.check_output(["openssl","dgst","-sha256","-sign",str(key)],
                                        input=deploy.approval_bytes(payload))
    return {"payload":payload, "signature":base64.b64encode(signature).decode()}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("sha256", help="从可信渠道独立核对的服务器包摘要")
    parser.add_argument("ticket")
    parser.add_argument("urls", nargs=2, metavar="HTTPS")
    parser.add_argument("--key", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    document = approve(args.candidate,args.sha256,args.ticket,args.urls,args.key)
    with args.output.open("x") as f:
        json.dump(document,f,ensure_ascii=False,allow_nan=False)
    print("已签发 24 小时发布审批", args.ticket, args.sha256)
