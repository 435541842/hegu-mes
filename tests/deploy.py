"""Exercise the real archive on disk. Never invoke the host's service manager."""
import importlib.util
import json
import subprocess
import shutil
from pathlib import Path
import sys
import tempfile
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from approve import approve

spec = importlib.util.spec_from_file_location("deployment", Path(__file__).resolve().parents[1] / "ops/deploy.py")
deploy = importlib.util.module_from_spec(spec)
spec.loader.exec_module(deploy)
archive = Path(sys.argv[1])
digest = deploy.checksum(archive.read_bytes())


def fails(fn):
    try:
        fn()
    except SystemExit:
        return
    raise AssertionError("unexpected success")


files = deploy.contents(archive, digest)
fails(lambda: deploy.contents(archive, "0" * 64))
with tempfile.TemporaryDirectory() as temporary:
    root = Path(temporary).resolve()
    target = deploy.prepare(root, files, digest)
    assert deploy.prepare(root, files, digest) == target
    (root / "current").symlink_to(root / "old")
    urls = ["https://site.invalid", "https://remote.invalid"]
    with patch.object(deploy.subprocess, "check_output", return_value="active"):
        fails(lambda: deploy.activate(root, target, urls))
        assert (root / "current").resolve() == root / "old"
    with patch.object(deploy.subprocess, "check_output", return_value="inactive"), \
         patch.object(deploy.subprocess, "run") as run, patch.object(deploy.time, "sleep"):
        run.return_value.returncode = 0
        deploy.activate(root, target, urls)
        assert (root / "current").resolve() == target
        assert run.call_args_list[1].kwargs["env"]["MES_CHECK_WORKER"] == "1"
        run.return_value.returncode = 1
        fails(lambda: deploy.activate(root, target, urls))
        assert run.call_args.args[0] == ["systemctl", "stop", "mes-worker.service", "mes.service"]
        fails(lambda: deploy.activate(root, target, ["https://site.invalid", "https://SITE.invalid:443/"]))
        fails(lambda: deploy.activate(root, target, ["https://user@site.invalid", urls[1]]))
        fails(lambda: deploy.activate(root, target, urls, rollback=True))
        run.return_value.returncode = 0
        other = deploy.prepare(root, files, "1" * 64)
        deploy.activate(root, other, urls)
        fails(lambda: deploy.activate(root, other, urls, rollback=True))
        (other / "SCHEMA256").write_text("incompatible")
        fails(lambda: deploy.activate(root, target, urls, rollback=True))
        assert (root / "current").resolve() == other
        (other / "SCHEMA256").write_bytes(files["SCHEMA256"])
        deploy.activate(root, target, urls, rollback=True)
        assert (root / "current").resolve() == target
        fails(lambda: deploy.activate(root, target, urls, rollback=True))
        fails(lambda: deploy.activate(root, other, urls, rollback=True))
        fails(lambda: deploy.activate(root, other, urls, fallback=other))
        (other / "SCHEMA256").write_text("drift")
        fails(lambda: deploy.activate(root, other, urls, fallback=target))
        (other / "SCHEMA256").write_bytes(files["SCHEMA256"])

        def failed_probe(cmd, **kwargs):
            fail = cmd[0] == "bash" and cmd[1].startswith(str(other))
            return subprocess.CompletedProcess(cmd, int(fail))

        run.side_effect = failed_probe
        fails(lambda: deploy.activate(root, other, urls, fallback=target))
        assert (root / "current").resolve() == target
        assert run.call_args.args[0] == ["systemctl", "is-active", "--quiet", "mes-worker.service"]
        fails(lambda: deploy.activate(root, other, urls, rollback=True))
        run.side_effect = None
        run.return_value.returncode = 1
        fails(lambda: deploy.activate(root, other, urls, fallback=target))
        assert run.call_args.args[0] == ["systemctl", "stop", "mes-worker.service", "mes.service"]

    # A real disposable signing key, never the factory key.
    key, pub = root/"test.key", root/"test.pub"
    subprocess.run(["openssl","genrsa","-out",str(key),"2048"],check=True,stderr=subprocess.DEVNULL)
    subprocess.run(["openssl","rsa","-in",str(key),"-pubout","-out",str(pub)],check=True)
    name = "hegu-mes-" + deploy.VERSION + ".tar.gz"
    shutil.copyfile(archive,root/name)
    report = dict(mode="release", version=deploy.VERSION, status="passed", artifacts={name:digest},
                  steps=[dict(name=s,status="passed") for s in deploy.RELEASE_STEPS],
                  schema=deploy.checksum(files["SCHEMA256"]), recoveryRows=1,
                  rolloutReview=dict(demo=True,cycles=3,closed=2,repeated=1,reopened=1,returned=1,
                      firstTwo=dict(broadcast=1,deliveries=6,missing=1),cursor=True,roleChecked=True),
                  industry=dict(demo=True,factories=2,templates=3,revision=8,production="food",
                      target="cosmetics",isolated=True,independent=True,restored=True,conflict=True,idempotent=True),
                  rolloutRisk=dict(demo=True,syntheticClock=True,backgroundScan=True,line=10,wave=1,oneCase=True,
                  first=[0,"admin"],escalation=[10,30],firstCycle=2,secondCycle=4,
                  independentReview=True,policyCancelled=True,loopback=True,unchangedScope=True),
                  rollout=dict(demo=True,pilot=1,waves=2,independent=True,reconciled=True,shiftPause=True,renewed=True,accepted=9,
                               partialRollback=10,waveRollback=[10,11],remaining=[9],final=[]),
                  expansion=dict(line=1, fullSigned=True, shifts=0, admitted=False,
                  deniedWithoutShift=True, revisionUnchanged=True), pilot=dict(line=1, feeds=2, confirmed=10, eligible=True, inspected=True, released=True, labRejected=True),
                  reconciliation=dict.fromkeys(deploy.BUSINESS_TABLES,1),
                  scan=dict(verdict="within-target", errors=0, clients=30, seconds=30, expected=900,
                            retries=90, latency=dict(samples=900,p95Ms=100,p99Ms=180)))
    (root/"release.json").write_text(json.dumps(report))
    approval = root/"approval.json"
    signed = approve(root,digest,"TEST-67",urls,key)
    approval.write_text(json.dumps(signed))
    with patch.object(deploy,"APPROVER",pub):
        def verify():
            deploy.verify_approval(approval,digest,files["SCHEMA256"],urls)
        verify()
        fails(lambda: deploy.verify_approval(None,digest,files["SCHEMA256"],urls))
        fails(lambda: deploy.verify_approval(approval,"0"*64,files["SCHEMA256"],urls))
        fails(lambda: deploy.verify_approval(approval,digest,b"other",urls))
        fails(lambda: deploy.verify_approval(approval,digest,files["SCHEMA256"],urls[::-1]))
        with patch.object(deploy.time,"time",return_value=signed["payload"]["expires"]):
            fails(verify)
        signed["payload"]["ticket"]="EDITED"
        approval.write_text(json.dumps(signed))
        fails(verify)
    (target / "wwwroot/index.html").write_bytes(b"damaged")
    fails(lambda: deploy.prepare(root, files, digest))
print("Verified staging, atomic symlink, checksum, drift, mocked start and failed startup containment, endpoint validation and guarded rollback")
