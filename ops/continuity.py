#!/usr/bin/env python3
"""PostgreSQL 17 recovery sets. Only restore into a new, isolated database."""
import argparse
import datetime as dt
import fcntl
import hashlib
import hmac
import json
import os
from pathlib import Path
import re
import shutil
import subprocess as sp
import tempfile
import time
import uuid

OPS = Path(__file__).resolve().parent
SITE = r'[A-Z][A-Z0-9-]{1,23}'
SPACE = r'(public|plant_[0-9a-f]{32})'
TASK = r'[0-9a-f]{32}\.(upload|xlsx|zip)'
RING = r'(key|revocation)-[a-zA-Z0-9-]+\.xml'
SET = r'mes-[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}'


def require(ok, message):
    if not ok:
        raise ValueError(message)


def folder(value):
    path = Path(value)
    require(path.is_absolute() and path.is_dir() and path.resolve() == path, '目录必须存在且使用真实绝对路径')
    return path


def separate(*paths):
    for i, p in enumerate(paths):
        for q in paths[:i]:
            require(not p.is_relative_to(q) and not q.is_relative_to(p) and not p.samefile(q), '目录不能重合或相互嵌套')


def digest(path):
    check = hashlib.sha256()
    with path.open('rb') as src:
        for chunk in iter(lambda: src.read(1024 * 1024), b''):
            check.update(chunk)
    return check.hexdigest()


def seal(raw):
    key = Path(os.environ['MES_DR_SECRET_FILE'])
    require(key.is_file() and not key.is_symlink() and not key.stat().st_mode & 0o007
            and 32 <= key.stat().st_size <= 4096, '独立清单密钥文件或权限无效')
    return hmac.new(key.read_bytes(), raw, 'sha256').hexdigest()


def run(*args, env=None):
    return sp.check_output(args, text=True, env=env).strip()


def sql(statement, env):
    return run('psql', '-XAtqw', '-v', 'ON_ERROR_STOP=1', '-c', statement, env=env)


def inventory(root):
    files = {}
    for p in sorted(root.rglob('*')):
        require(not p.is_symlink(), '恢复集包含链接')
        name = p.relative_to(root).as_posix()
        if p.is_dir():
            require(re.fullmatch(SITE + r'(/(keys|tasks))?', name), '恢复集包含未知目录')
            continue
        require(p.is_file(), '无法备份特殊文件')
        if name in ('manifest.json', 'manifest.mac'):
            continue
        require(name in ('mes.dump', 'SHA256', 'contents') or
                re.fullmatch(f'{SITE}/(keys/{RING}|tasks/{TASK})', name), '存在未授权文件')
        files[name] = digest(p)
    return files


def verify(root):
    root = folder(root)
    for name in ('manifest.json', 'manifest.mac'):
        p = root/name
        require(p.is_file() and not p.is_symlink(), '缺少清单或签名')
    raw = (root/'manifest.json').read_bytes()
    require(hmac.compare_digest(seal(raw), (root/'manifest.mac').read_text().strip()), '清单认证失败')
    info = json.loads(raw)
    require(info['format'] == 1 and re.fullmatch(SET, info['id']) and
            0 < info['point'] <= int(time.time()) and 'MAIN' in info['sites'], '恢复集标识或时钟无效')
    require(inventory(root) == info['files'], '文件校验失败')
    for site, space in info['sites'].items():
        require(re.fullmatch(SITE, site) and re.fullmatch(SPACE, space) and
                (root/site/'keys').is_dir() and (root/site/'tasks').is_dir(), '工厂目录不完整')
    run('pg_restore', '--list', root/'mes.dump')
    return info


def config():
    if os.getenv('MES_DR_SITES_FILE'):
        return json.loads(Path(os.environ['MES_DR_SITES_FILE']).read_text())
    return {'MAIN': {'keys': os.environ['MES_KEY_DIR'], 'tasks': os.environ['MES_TRANSFER_DIR']}}


def capture(temp, name, roots):
    # Retain an exported MVCC snapshot while pg_dump and the attachment index read it.
    with sp.Popen(['psql','-XAtqw','-v','ON_ERROR_STOP=1'], stdin=sp.PIPE, stdout=sp.PIPE, text=True) as conn:
        try:
            conn.stdin.write("begin isolation level repeatable read read only; select pg_export_snapshot(),floor(extract(epoch from transaction_timestamp()))::bigint;\n")
            conn.stdin.flush()
            snapshot, point = conn.stdout.readline().strip().split('|')
            require(re.fullmatch('[a-fA-F0-9-]+',snapshot), '无法取得事务快照')
            def read(query):
                return sql(f"begin isolation level repeatable read read only; set transaction snapshot '{snapshot}'; {query}; commit", os.environ)
            sites = json.loads(read("select json_object_agg(code,space) from public.group_nodes where space is not null"))
            require('MAIN' in sites and set(sites) == set(roots), '必须为每个已注册工厂单独配置目录')
            backup = Path(run('bash', OPS/'backup.sh', env=dict(os.environ,MES_BACKUP_DIR=str(temp), MES_PG_SNAPSHOT=snapshot)))
            for f in backup.iterdir():
                f.rename(temp/f.name)
            backup.rmdir()
            for site, space in sites.items():
                require(re.fullmatch(SITE,site) and re.fullmatch(SPACE,space), '异常工厂标识')
                tasks = temp/site/'tasks'
                tasks.mkdir(parents=True)
                keys = temp/site/'keys'
                keys.mkdir()
                refs = read(f"""select source,coalesce(digest,'') from {space}.transfers where not expired and source is not null
                                union select artifact,'' from {space}.transfers where not expired and artifact is not null""")
                for ref in refs.splitlines():
                    file, expected = ref.split('|')
                    require(re.fullmatch(TASK,file), '任务文件名无效')
                    p = roots[site]['tasks']/file
                    require(p.is_file() and not p.is_symlink(), '任务文件缺失')
                    shutil.copyfile(p,tasks/file)
                    require(not expected or digest(tasks/file) == expected.lower(), '上传文件摘要不符')
                for p in roots[site]['keys'].iterdir():
                    if p.suffix != '.xml':
                        continue
                    require(p.is_file() and not p.is_symlink() and re.fullmatch(RING,p.name), '密钥环文件无效')
                    if p.name.startswith('key-'):
                        require(b'encryptedSecret' in p.read_bytes(), '只允许备份受证书保护的密钥环')
                    shutil.copyfile(p, keys/p.name)
                require(any(keys.glob('key-*.xml')), '密钥环为空')
        finally:
            conn.stdin.close()
            conn.wait()
    require(conn.returncode == 0, '快照事务异常')
    info = dict(format=1,id=name,point=int(point),sites=sites,files=inventory(temp))
    raw = json.dumps(info,sort_keys=True).encode()
    (temp/'manifest.json').write_bytes(raw)
    (temp/'manifest.mac').write_text(seal(raw))
    return verify(temp)


def snapshot():
    local, remote = [folder(os.environ[k]) for k in ('MES_BACKUP_DIR','MES_DR_MIRROR')]
    roots = {s:{k:folder(paths[k]) for k in ('keys','tasks')} for s,paths in config().items()}
    separate(local,remote,*(p for dirs in roots.values() for p in dirs.values()))
    name = time.strftime('mes-%Y%m%dT%H%M%SZ-',time.gmtime()) + uuid.uuid4().hex[:12]
    floor = int(os.getenv("MES_DR_MIN_FREE_MIB","1024"))
    require(floor>0 and min(shutil.disk_usage(p).free for p in (local,remote))>=floor*1048576,
            '恢复卷剩余空间不足，保留最后一次有效备份')
    with tempfile.TemporaryDirectory(dir=local) as tmp:
        info = capture(Path(tmp),name,roots)
        Path(tmp).rename(local/name)
    size = sum((local/name/path).stat().st_size for path in info['files'])
    require(shutil.disk_usage(remote).free >= size+floor*1048576, '异地卷空间不足')
    with tempfile.TemporaryDirectory(dir=remote) as tmp:
        shutil.copytree(local/name,tmp,dirs_exist_ok=True,symlinks=True)
        require(verify(Path(tmp)) == info, '异地回读校验失败')
        Path(tmp).rename(remote/name)
    print(remote/name)
    return info


def isolated():
    # No inherited service, options, password, hostaddr or source connection string.
    env = {k:v for k,v in os.environ.items() if not k.startswith(('PG','MES_'))}
    port = int(os.environ['MES_DR_PORT'])
    user = os.environ['MES_DR_USER']
    require(1024 <= port <= 65535 and re.fullmatch('[A-Za-z0-9_]+',user), '演练实例配置无效')
    return dict(env,PGHOST='127.0.0.1',PGPORT=str(port),PGUSER=user,PGDATABASE='postgres',
                PGPASSFILE=os.environ['MES_DR_PASSFILE'], PGCONNECT_TIMEOUT='5')


def rehearse(bundle, out):
    info = verify(bundle)
    require(bundle.name == info['id'], '异地副本目录与清单不匹配')
    env = isolated()
    require(sql("show cluster_name",env) == "mes-recovery", "演练实例必须以 mes-recovery 单独标记")
    out = folder(out)
    separate(out,bundle)
    with tempfile.TemporaryDirectory(dir=out) as tmp:
        copy = Path(tmp)
        shutil.copytree(bundle,copy,dirs_exist_ok=True,symlinks=True)
        require(verify(copy)==info,'演练区回读失败')
        db = run('bash',OPS/'restore-check.sh',copy,env=env).splitlines()[-1]
        require(re.fullmatch('mes_restore_[0-9]{14}_[0-9a-f]{8}',db),'演练库名称异常')
        env['PGDATABASE'] = db
        require(json.loads(sql("select json_object_agg(code,space) from public.group_nodes where space is not null",env))==info['sites'], '恢复工厂清单不符')
        # Never run application workers or reuse restored sessions. Do not release reserved stock.
        run('psql','-Xqwv','ON_ERROR_STOP=1','-f',OPS/'quarantine.sql',env=env)
        counts = {}
        for site, space in info['sites'].items():
            counts[site] = int(sql(f'select count(*) from {space}.grants where active',env))
            host = f"Host=127.0.0.1;Port={env['PGPORT']};Username={env['PGUSER']};Database={db};SSL Mode=Disable"
            cert = {k:os.environ[k+'_'+site] if k+'_'+site in os.environ else os.environ.get(k,'')
                    for k in ['MES_KEY_CERT','MES_KEY_PASSWORD','MES_PREVIOUS_KEY_CERT','MES_PREVIOUS_KEY_PASSWORD']}
            audit = dict(env,**cert,MES_DB=host,MES_FACTORY_CODE=site,MES_KEY_DIR=str(copy/site/'keys'),
                         MES_TRANSFER_DIR=str(copy/site/'tasks'),MES_DEMO='0')
            dll = os.getenv('MES_DR_API',str(OPS.parent/'Hegu.MES.Api.dll'))
            sp.run(['dotnet',dll,'--audit-recovery'],env=audit,check=True)
        require(verify(copy)==info,'演练中恢复集发生变化')
        copy.rename(out/db)
    print('隔离授权',json.dumps(counts))
    print(db)
    return info


def stage(base, destination, name=None, instant=None):
    """Prepare a new PostgreSQL data directory only. Start and promotion belong to the operator."""
    base = folder(base)
    parent = folder(destination.parent)
    wal = folder(parent/'wal')
    require(not destination.exists() and not destination.is_symlink() and not destination.is_relative_to(base)
            and not destination.is_relative_to(wal), '目标必须是全新独立目录')
    require(bool(name) != bool(instant), '请指定唯一恢复点')
    if name:
        require(re.fullmatch('[a-zA-Z0-9_-]{1,63}',name), '恢复点名称无效')
        setting = f"recovery_target_name='{name}'"
    else:
        at = dt.datetime.fromisoformat(instant.replace('Z','+00:00'))
        require(at.tzinfo and at <= dt.datetime.now(dt.timezone.utc), '恢复时间须带时区且不晚于当前时间')
        setting = f"recovery_target_time='{at.isoformat()}'"
    require((base/'PG_VERSION').read_text().strip()=='17' and not (base/'postmaster.pid').exists()
            and not any(p.is_symlink() for p in base.rglob('*')), '需要停用且无外部表空间的 PostgreSQL 17 基线')
    with tempfile.TemporaryDirectory(dir=parent) as tmp:
        data = Path(tmp)
        shutil.copytree(base,data,dirs_exist_ok=True,symlinks=True)
        require(not any(p.is_symlink() for p in data.rglob('*')), '不支持链接')
        sp.run(['pg_verifybackup',str(data)],check=True)
        require(not (data/'standby.signal').exists() and not (data/'recovery.signal').exists(), '不能复用已有的恢复配置')
        # Discard all upstream connection settings, external hooks and replication sender settings.
        (data/'postgresql.auto.conf').write_text('')
        (data/'pg_hba.conf').write_text('host all all 127.0.0.1/32 scram-sha-256\n')
        (data/'postgresql.conf').write_text(
            "listen_addresses='127.0.0.1'\nport=55454\nunix_socket_directories=''\n"
            "archive_mode=off\nprimary_conninfo=''\nrestore_command='cp ../wal/%f %p'\n"
            "recovery_target_action='pause'\n"+setting+'\n')
        (data/'recovery.signal').touch()
        data.rename(destination)


def publish(action, info, seconds, success):
    directory = folder(os.environ['MES_DR_STATUS'])
    path = directory/(action+'.json')
    event = dict(ok=success,at=int(time.time()),seconds=seconds)
    if success:
        event.update(point=info['point'],id=info['id'])
    # Each producer owns its own status file. Preserve the previous good point on failure.
    try:
        prior = json.loads(path.read_bytes()) if path.exists() and path.stat().st_size<=16384 else {}
        if not isinstance(prior,dict) or not isinstance(prior.get('history'),list):
            prior = {}
    except (UnicodeError,json.JSONDecodeError):
        prior = {}
    if not success and prior.get('last'):
        last = prior['last']
    else:
        last = event if success else None
    doc = dict(last=last,history=[event]+prior.get('history',[])[:11])
    with tempfile.NamedTemporaryFile(dir=directory,delete=False) as f:
        f.write(json.dumps(doc).encode())
        f.flush()
        os.fsync(f.fileno())
        os.fchmod(f.fileno(),0o640)
    os.replace(f.name,path)


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser()
    cmds = parser.add_subparsers(dest='action',required=True)
    cmds.add_parser('snapshot')
    cmds.add_parser('verify').add_argument('bundle',type=Path)
    dr = cmds.add_parser('drill')
    dr.add_argument('output',type=Path)
    dr.add_argument('--bundle',type=Path)
    pitr = cmds.add_parser('stage-pitr')
    pitr.add_argument('base',type=Path)
    pitr.add_argument('destination',type=Path)
    goal = pitr.add_mutually_exclusive_group(required=True)
    goal.add_argument('--name')
    goal.add_argument('--time')
    args = parser.parse_args()
    if args.action == 'stage-pitr':
        stage(args.base,args.destination,args.name,args.time)
        return
    if args.action == 'verify':
        print(verify(args.bundle)['id'])
        return
    with (folder(os.environ['MES_DR_STATUS'])/(args.action+'.lock')).open('a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        start = time.monotonic()
        info = None
        try:
            if args.action == 'snapshot':
                info = snapshot()
            else:
                mirror = folder(os.environ['MES_DR_MIRROR'])
                bundle = args.bundle or max((p for p in mirror.iterdir() if re.fullmatch(SET,p.name)),key=lambda p:p.name)
                require(bundle.parent==mirror and re.fullmatch(SET,bundle.name), '仅从配置的异地副本演练')
                info = rehearse(bundle,args.output)
        finally:
            publish(args.action,info,max(1,int(time.monotonic()-start+0.999)),info is not None)


if __name__ == '__main__':
    main()
