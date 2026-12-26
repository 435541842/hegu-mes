#!/usr/bin/env python3
"""Isolated, fail-closed CI for a checkout or a source distribution."""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import shutil
import signal
import subprocess as sp
import tempfile
import time
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = ET.parse(ROOT / 'src/Directory.Build.props').findtext('PropertyGroup/Version')
PREFIX = 'hegu-mes-' + VERSION
SKIP = {'.git', '.local', 'node_modules', 'bin', 'obj', 'build', 'dist', '.gradle',
        'wwwroot', 'TestResults', '__pycache__', '.DS_Store', '.idea'}
BASELINE = {'p95Ms': 350, 'p99Ms': 700}
SUITES = ['identity', 'notifications', 'alerts', 'lifecycle', 'freeze', 'line-cases', 'production-board',
          'andon', 'eam', 'sop', 'ebr', 'pilot', 'workspace-load']


def insist(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write(path, data):
    temp = path.with_suffix('.tmp')
    temp.write_text(json.dumps(data, indent=2, ensure_ascii=False, allow_nan=False) + '\n')
    temp.replace(path)


def snapshot(dest, work):
    paths = ['.gitignore', '.github/workflows', 'Hegu.MES.sln', 'README.md',
             'android', 'src', 'web', 'ops', 'scripts', 'docs', 'tests']
    with zipfile.ZipFile(dest, 'x', zipfile.ZIP_DEFLATED) as archive:
        for base in paths:
            root = ROOT / base
            insist(root.exists() and not root.is_symlink(), '缺少或链接源目录 ' + base)
            for p in sorted(root.rglob('*')) if root.is_dir() else [root]:
                name = p.relative_to(ROOT)
                if SKIP.intersection(name.parts) or p.suffix in {'.log', '.pyc', '.iml'}:
                    continue
                insist(not p.is_symlink(), '禁止源码链接 ' + str(name))
                if p.is_dir():
                    continue
                insist(p.is_file() and p.suffix.lower() not in {
                    '.pfx', '.p12', '.pem', '.key', '.crt', '.jks', '.keystore', '.apk',
                    '.dump', '.sqlitedb', '.zip', '.tar', '.gz'} and
                    not p.name.lower().startswith('.env') and p.name != 'local.properties',
                    '请移出本地配置或私有文件 ' + str(name))
                archive.write(p, PREFIX + '/' + str(name))
    with zipfile.ZipFile(dest) as archive:
        insist(archive.testzip() is None, '源码 zip 校验失败')
        archive.extractall(work)
        return len(archive.namelist())


def test_counts(folder):
    result = {}
    for trx in folder.glob('*.trx'):
        run = ET.parse(trx)
        stats = run.find('.//{*}Counters').attrib
        insist(int(stats['total']) > 0 and stats['total'] == stats['passed'], '测试失败或跳过')
        suites = {item.attrib['storage'].split('/')[-1] for item in run.findall('.//{*}UnitTest')}
        insist(len(suites) == 1, '无法识别测试程序集')
        result[suites.pop().lower()] = int(stats['passed'])
    for key, minimum in [('domain.tests', 434), ('application.tests', 29), ('integrationtests', 47), ('architecturetests', 19)]:
        insist(result.get('hegu.mes.' + key + '.dll', 0)
               >= minimum, '回归集缺失或缩小 ' + key)
    return result


def performance(data):
    lat = data['latency']
    insist(data['kind'] == 'scan' and data['clients'] == 30 and data['seconds'] == 30
           and not data['replay'] and data['completed'] == data['rounds'] == 30
           and data['expected'] == lat['samples'] == 900 and data['retries'] == 90
           and data['errors'] == 0 and not data['timing']['interrupted']
           and 29995 <= data['timing']['elapsedMs'] <= 32500 and not lat['overRange']
           and data['limits'] == BASELINE and data['verdict'] == 'within-target'
           and 0 <= lat['p95Ms'] <= BASELINE['p95Ms']
           and lat['p95Ms'] <= lat['p99Ms'] <= BASELINE['p99Ms'], '性能或对账基线未通过')
    return {key: data[key] for key in ['clients','seconds','expected','retries','errors','latency','limits','verdict']}


def environment():
    # Only pass build prerequisites. Never inherit MES credentials, external sinks or test switches.
    env = {k: v for k, v in os.environ.items() if k in {
        'HOME','USER','TMPDIR','PATH','LANG','LC_ALL','JAVA_HOME','ANDROID_HOME','ANDROID_SDK_ROOT',
        'GRADLE_BIN','GRADLE_USER_HOME','CHROME','DOTNET_ROOT','SystemRoot','DEVELOPER_DIR'}}
    return dict(env, HEGU_TEST_PORT='55447', PYTHONDONTWRITEBYTECODE='1', TZ='Asia/Shanghai',
                DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')


class Pipeline:
    def __init__(self, args, output, logs):
        self.args, self.out, self.logs = args, output, logs
        self.report = dict(version=VERSION, mode=args.mode, offline=args.offline,
                           run=output.name, status='running', steps=[])
        self.env = environment()

    def step(self, name, task):
        print('→', name, flush=True)
        row = dict(name=name, status='failed')
        self.report['steps'].append(row)
        self.log = self.logs / (name + '.log')
        start = time.monotonic()
        try:
            result = task()
            row['status'] = 'passed'
            return result
        finally:
            row['seconds'] = round(time.monotonic() - start, 2)
            write(self.out/'report.json', self.report)

    def run(self, *args, timeout=900, **env):
        with self.log.open('ab') as log:
            proc = sp.Popen(args, cwd=self.src, env={**self.env, **env}, stdout=log,
                            stderr=sp.STDOUT, start_new_session=True)
            try:
                if proc.wait(timeout=timeout):
                    raise RuntimeError('步骤失败，详见 ' + str(self.log))
            except BaseException:
                try:
                    os.killpg(proc.pid, signal.SIGTERM)
                    proc.wait(timeout=15)
                except ProcessLookupError:
                    pass
                except sp.TimeoutExpired:
                    os.killpg(proc.pid, signal.SIGKILL)
                    proc.wait()
                raise

    def shell(self, cmd, **env):
        self.run('bash','-euo','pipefail','-c','source scripts/env.sh; ' + cmd, **env)

    def prepare(self, temp):
        self.src = temp / PREFIX
        self.candidate = temp / 'candidate'
        self.candidate.mkdir()
        self.report['files'] = snapshot(self.candidate/(PREFIX+'-source.zip'), temp)
        local = self.src/'.local'
        local.mkdir()
        (local/'ci-sandbox').touch()
        for name in ('dotnet','node_modules','pgtools'):
            path = ROOT/'.local'/name
            if path.is_dir():
                (local/name).symlink_to(path)
        tools = local/'pgtools/dist/bin'
        if not tools.is_dir():
            initdb = shutil.which('initdb')
            pg = Path(initdb).parent if initdb else Path(sp.check_output(['pg_config','--bindir'], text=True).strip())
            tools.parent.mkdir(parents=True, exist_ok=True)
            tools.symlink_to(pg)
        self.env['PATH'] = str(tools) + ':' + self.env['PATH']
        self.shell("psql --version | grep ' 17\\.'; dotnet --version; node --version; npm --version")
        self.shell("python3 scripts/audit.py > .local/audit.json")
        shutil.copyfile(local/'audit.json', self.out/'audit.json')
        self.run('python3','tests/ci.py')
        self.run('python3','tests/continuity.py')
        self.run('python3','tests/capacity_budget.py')
        self.run('node','--test','tests/capacity.test.mjs')

    def restore(self):
        npm = ['npm','--prefix','web','ci','--no-fund','--no-audit']
        extra = ''
        if self.args.offline:
            npm.append('--offline')
            cache = ROOT/'.local/nuget'
            insist(cache.is_dir(), '缺少 NuGet 缓存')
            (self.src/'.local/nuget').symlink_to(cache)
            extra = ' --source "$NUGET_PACKAGES" -p:NuGetAudit=false'
        self.run(*npm)
        self.shell('dotnet restore Hegu.MES.sln --locked-mode --disable-build-servers -m:1' + extra)

    def net(self):
        self.shell('export HEGU_TEST_PG=1 HEGU_TEST_PG_PASSWORD="$(cat .local/dbpass)"; '
                   'dotnet test Hegu.MES.sln -m:1 --no-restore --disable-build-servers '
                   '--logger trx --results-directory .local/results')
        self.report['tests'] = test_counts(self.src/'.local/results')
        (self.src/'.local/ci-built').touch()

    def package(self):
        self.run('bash','scripts/release.sh')
        archive, = (self.src/'.local').glob('mes-*.tar.gz')
        self.bundle = Path(str(archive)[:-7])
        schema = self.bundle/'SCHEMA256'
        insist(schema.read_bytes() == (self.src/'tests/fixtures/8.1.0-SCHEMA256').read_bytes(),
               '已发布迁移清单不一致')
        self.report['schema'] = digest(schema)
        self.run('python3','tests/deploy.py',str(archive))
        shutil.copyfile(archive, self.candidate/(PREFIX+'.tar.gz'))
        shutil.copyfile(self.bundle/'ops/deploy.py',self.candidate/'deploy.py')

    def android(self):
        self.run('bash','scripts/android.sh', OFFLINE=str(int(self.args.offline)))
        self.run('bash','tests/sign-pda.sh')
        folder = self.src/'android/app/build/outputs/apk'
        for path in (folder/'debug/app-debug.apk', folder/'release/app-release-unsigned.apk'):
            sdk = Path(self.env.get('ANDROID_HOME', Path.home()/'Library/Android/sdk'))
            self.run(str(sdk/'build-tools/34.0.0/zipalign'),'-c','4',str(path))
            shutil.copyfile(path, self.candidate/('hegu-pda-3.6.0-'+path.name[4:]))

    def drill(self):
        self.report['labFreeMiB'] = shutil.disk_usage(self.src).free // 1048576
        try:
            self.run('bash','scripts/drill.sh', MES_RELEASE=str(self.bundle), BROWSER_TEST='1',
                 SOAK_SECONDS='30', MES_API_POOL_MAX='24', MES_SCAN_RESERVE='8',
                 MES_CAPACITY_P95_MS=str(BASELINE['p95Ms']), MES_CAPACITY_P99_MS=str(BASELINE['p99Ms']))
        except BaseException:
            # Local logs only. Do not put database or service logs in public reports.
            for path in (self.src/'.local').glob('drill-*/*.log'):
                if path.is_file() and not path.is_symlink():
                    shutil.copyfile(path, self.logs/('lab-'+path.name))
            raise
        lab, = (self.src/'.local').glob('drill-*')
        expected = (lab/'expected').read_bytes()
        insist(expected and expected == (lab/'actual').read_bytes() == (lab/'recovered').read_bytes(),
               '恢复校验失败')
        self.report['recoveryRows'] = len(expected.splitlines())
        manifest = json.loads((lab/'baseline.json').read_bytes())
        insist(manifest['schema'] == 61 and len(manifest['tables']) == 37 and manifest['tables']['industry_profiles']['rows']==2
               and manifest['tables']['measure_policies']['rows']==1 and manifest['tables']['weighings']['rows']==3
               and manifest['tables']['process_versions']['rows']==2 and manifest['tables']['process_bindings']['rows']==1
               and manifest['tables']['process_records']['rows']==3
               and manifest['tables']['lab_standards']['rows']==2 and manifest['tables']['lab_samples']['rows']==1
               and manifest['tables']['lab_events']['rows']==4
               and manifest['tables']['industry_versions']['rows']==2, '核账范围缺失')
        trial = json.loads((lab/'trial.json').read_bytes())
        inspection = json.loads((lab/'inspect.json').read_bytes())
        pilot = dict(line=inspection['line'], feeds=trial['feeds'], confirmed=trial['confirmed'],
                     eligible=trial['eligible'], inspected=trial['inspected'],
                     released=trial['batch']['state']=='已放行', labRejected=inspection['passed'] is False)
        insist(inspection['release']==VERSION and 'production' in inspection['failed'] and pilot == dict(
            line=1, feeds=2, confirmed=10, eligible=True, inspected=True, released=True, labRejected=True),
            '单线试运行或隔离环境拦截证据缺失')
        expansion = json.loads((lab/'assessment.json').read_bytes())
        insist(expansion == dict(line=1, fullSigned=True, shifts=0, admitted=False, deniedWithoutShift=True,
               revisionUnchanged=True), '未完班扩线拦截未通过')
        self.report['expansion'] = expansion
        self.report['pilot'] = pilot
        for name in ('trial.json', 'inspect.json', 'assessment.json'):
            shutil.copyfile(lab/name, self.out/name)
        self.report['reconciliation'] = {k: v['rows'] for k,v in manifest['tables'].items()}
        self.report['scan'] = performance(json.loads((lab/'capacity.json').read_bytes()))
        shutil.copyfile(lab/'capacity.json', self.out/'capacity.json')
        insist(not list(lab.glob('db*/postmaster.pid')), '临时数据库未完成停机')
        # Free the disposable HA copies before the 100k workspace test.
        shutil.rmtree(lab)

    def execute(self, temp):
        release = self.args.mode == 'release'
        self.step('source', lambda: self.prepare(temp))
        self.step('dependencies', self.restore)
        self.step('web',lambda: self.shell('bash scripts/test-web.sh; npm --prefix web run build'))
        self.step('package',self.package)
        if release:
            self.step('pda',self.android)
            self.step('ha',self.drill)
        try:
            self.step('postgres', lambda: self.run('bash','scripts/db.sh'))
            self.step('dotnet',self.net)
            self.step('weighing',lambda: self.run('bash','scripts/test.sh', CORE_ONLY='1',
                WEIGH_TEST='1', BROWSER_TEST=str(int(release))))
            self.step('process',lambda: self.run('bash','scripts/test.sh', CORE_ONLY='1',
                PROCESS_TEST='1', BROWSER_TEST=str(int(release))))
            self.step('lab',lambda: self.run('bash','scripts/test.sh', CORE_ONLY='1',
                LAB_TEST='1', BROWSER_TEST=str(int(release))))
            self.step('engine',lambda: self.run('bash','scripts/test.sh', CORE_ONLY='1',
                ENGINE_TEST='1', BROWSER_TEST=str(int(release))))
            self.step('bulk-stock',lambda: self.run('bash','scripts/test.sh', CORE_ONLY='1',
                BULK_STOCK_TEST='1', BROWSER_TEST=str(int(release))))
            self.step('business' if release else 'core', lambda: self.run(
                'bash','scripts/test.sh', CORE_ONLY=str(int(not release)),
                BROWSER_TEST=str(int(release)), timeout=3000))
            self.step('concurrency',lambda: self.run('bash','scripts/scan-load.sh'))
            self.step('observability',lambda: self.run('node','tests/observability.mjs', BROWSER_TEST=str(int(release))))
            if release:
                for name in SUITES:
                    self.step(name,lambda: self.run('bash','scripts/'+name+'.sh', BROWSER_TEST='1'))
        finally:
            if (self.src/'.local/pgdata/postmaster.pid').exists():
                self.step('stop-db',lambda: self.run('bash','scripts/db.sh','stop'))
        if release:
            sample = json.loads((self.src/'.local/rollout.json').read_bytes())
            insist(sample.pop('release')==VERSION and sample.pop('checks')>40 and sample==dict(
                demo=True,pilot=1,waves=2,independent=True,reconciled=True,shiftPause=True,renewed=True,accepted=9,partialRollback=10,
                waveRollback=[10,11],remaining=[9],final=[]), '灰度放线及回退验证不完整')
            risk = json.loads((self.src/'.local/rollout-risk.json').read_bytes())
            insist(risk.pop('release') == VERSION and risk == dict(demo=True,syntheticClock=True,backgroundScan=True,line=10,wave=1,oneCase=True,
                  first=[0,"admin"],escalation=[10,30],firstCycle=2,secondCycle=4,
                  independentReview=True,policyCancelled=True,loopback=True,unchangedScope=True), '缺少灰度风险自动巡检与分级通知证据')
            review = json.loads((self.src/'.local/rollout-review.json').read_bytes())
            insist(review.pop('release') == VERSION and review == dict(demo=True,cycles=3,closed=2,repeated=1,reopened=1,returned=1,
                      firstTwo=dict(broadcast=1,deliveries=6,missing=1),cursor=True,roleChecked=True),
                   '复盘响应、退回与复发核查未通过')
            self.report['rolloutReview'] = review
            shutil.copyfile(self.src/'.local/rollout-review.json', self.out/'rollout-review.json')
            industry = json.loads((self.src/'.local/industry.json').read_bytes())
            insist(industry.pop('release') == VERSION and industry == dict(demo=True,factories=2,templates=3,revision=8,production="food",
                      target="cosmetics",isolated=True,independent=True,restored=True,conflict=True,idempotent=True),
                   '缺少行业配置隔离与复核验证')
            self.report['industry'] = industry
            shutil.copyfile(self.src/'.local/industry.json', self.out/'industry.json')
            self.report['rolloutRisk'] = risk
            shutil.copyfile(self.src/'.local/rollout-risk.json', self.out/'rollout-risk.json')
            self.report['rollout'] = sample
            shutil.copyfile(self.src/'.local/rollout.json', self.out/'rollout.json')
            self.report['artifacts'] = {p.name:digest(p) for p in sorted(self.candidate.iterdir())}
            self.report['status'] = 'passed'
            write(self.candidate/'release.json', self.report)
            self.candidate.rename(self.out/'candidate')
        self.report['status'] = 'passed'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode',choices=['check','release'])
    parser.add_argument('--offline',action='store_true')
    args = parser.parse_args()
    os.umask(0o077)
    local, dist = ROOT/'.local', ROOT/'dist/ci'
    local.mkdir(exist_ok=True)
    dist.mkdir(parents=True, exist_ok=True)
    with (local/'ci.lock').open('a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX | fcntl.LOCK_NB)
        output = Path(tempfile.mkdtemp(prefix=args.mode+'-',dir=dist))
        logs = local/('ci-'+output.name)
        logs.mkdir()
        print('CI',output,flush=True)
        pipeline = Pipeline(args, output, logs)
        try:
            with tempfile.TemporaryDirectory(prefix='ci-work-',dir=local) as temp:
                pipeline.execute(Path(temp))
        except BaseException:
            pipeline.report['status'] = 'failed'
            raise
        finally:
            write(output/'report.json',pipeline.report)
        print('PASS',output,flush=True)


if __name__ == '__main__':
    main()
