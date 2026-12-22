"""Local failure injection only. Never takes a database path, endpoint or PID from the user."""
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import ssl
import subprocess as sp
import tempfile
import time
import urllib.request

ROOT = Path.cwd()
HOST = '127.0.0.1'
IDS = (1,2,3)
pg = lambda i: 55510+i
rest = lambda i: 56510+i
client = lambda i: 56310+i
peer = lambda i: 56320+i
addr = lambda port: f'{HOST}:{port}'
url = lambda port: 'http://'+addr(port)
env = {k:v for k,v in os.environ.items() if not k.upper().startswith(
    ('PG','ETCD','PATRONI','MES_', 'ASPNETCORE_', 'DOTNET_URLS','Kestrel'.upper()))}
env.update(NO_PROXY=HOST, no_proxy=HOST, LC_ALL='C', LANG='C')
work = Path(tempfile.mkdtemp(prefix='auto-',dir=ROOT/'.local'))
print('隔离演练',work)
logs=[]
apps=[]
members={}
agents={}
pw=secrets.token_hex(20)
repl=secrets.token_hex(20)
secret=secrets.token_hex(18)
pgtools=work/'bin'
pgtools.mkdir()
for binary in ('pg_ctl','pg_controldata','pg_isready','postgres','initdb','pg_rewind','pg_basebackup','pg_waldump','psql'):
    (pgtools/binary).symlink_to(shutil.which(binary))


def launch(name, args, cwd=work, extra=None):
    path=work/(name+'.log')
    logs.append(path)
    with path.open('ab') as out:
        return sp.Popen(args,cwd=cwd,env={**env,**(extra or {})},stdout=out,stderr=sp.STDOUT)


def stop(p):
    if p.poll() is None:
        p.terminate()
        p.wait(timeout=35)


def wait(label, condition, timeout=70):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        try:
            if condition(): return
        except (OSError,ValueError,sp.SubprocessError): pass
        time.sleep(.4)
    raise RuntimeError(label+' 超时')


def sql(i, query, timeout=4):
    return sp.check_output(['psql','-XAtqw','-h',HOST,'-U','postgres','-p',str(pg(i)),
        '-d','postgres','-v','ON_ERROR_STOP=1','-c',query],text=True,timeout=timeout,stderr=sp.DEVNULL,
        env={**env,'PGPASSWORD':pw,'PGCONNECT_TIMEOUT':'2'}).strip()


def check(port,path,ctx=None):
    with urllib.request.urlopen(('https://' if ctx else 'http://')+addr(port)+path,timeout=2,context=ctx) as r:
        return r.status in (200,204)


def primary(i):
    try: return check(rest(i),'/primary') and sql(i,'select not pg_is_in_recovery()')=='t'
    except (OSError,sp.SubprocessError): return False


def replicas(i,count):
    return sql(i,"select count(*)="+str(count)+" and bool_or(sync_state in ('sync','quorum')) from pg_stat_replication where state='streaming'")=='t'


def start_member(i):
    members[i]=launch(f'etcd{i}', ['etcd','--name',f'e{i}','--data-dir',str(work/f'e{i}'),
        '--listen-client-urls',url(client(i)),'--advertise-client-urls',url(client(i)),
        '--listen-peer-urls',url(peer(i)),'--initial-advertise-peer-urls',url(peer(i)),
        '--initial-cluster',','.join(f'e{j}='+url(peer(j)) for j in IDS),
        '--initial-cluster-token',work.name,'--log-level','warn'])


def start_agent(i):
    cfg={'scope':'hegu-'+work.name,'name':f'db{i}',
        'etcd3':{'hosts':[addr(client(j)) for j in IDS]},
        'restapi':{'listen':addr(rest(i)),'connect_address':addr(rest(i))},
        'bootstrap':{
            'dcs':{'ttl':20,'loop_wait':2,'retry_timeout':4,'synchronous_mode':True,
                'synchronous_mode_strict':True,'synchronous_node_count':1,
                'postgresql':{'use_pg_rewind':True,'parameters':{'wal_log_hints':'on','synchronous_commit':'remote_apply'}}},
            'initdb':[{'encoding':'UTF8'},{'locale':'C'},{'auth-host':'scram-sha-256'}],
            'pg_hba':['host replication replica 127.0.0.1/32 scram-sha-256','host all all 127.0.0.1/32 scram-sha-256']},
        'postgresql':{'data_dir':str(work/f'db{i}'),'bin_dir':str(pgtools),'listen':addr(pg(i)),
            'connect_address':addr(pg(i)),'pgpass':str(work/f'pass{i}'),
            'authentication':{'superuser':{'username':'postgres','password':pw},
                'replication':{'username':'replica','password':repl}},
            'parameters':{'unix_socket_directories':'','timezone':'Asia/Shanghai'}}}
    config=work/f'db{i}.yml'
    config.write_text(json.dumps(cfg))
    agents[i]=launch(f'patroni{i}', ['patroni',str(config)])


def run():
    for port in [5311,5312,5321,5322,5341,5342]+[f(i) for i in IDS for f in [pg,rest,client,peer]]:
        with socket.socket() as s:
            s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
            s.bind((HOST,port))
    for i in IDS: start_member(i)
    wait('etcd',lambda:all(check(client(i),'/health') for i in IDS),15)
    print('etcd 3/3')
    start_agent(1)
    wait('数据库引导',lambda:primary(1),90)
    start_agent(2)
    start_agent(3)
    wait('同步复制',lambda:replicas(1,2))
    print('Patroni ready, db1 primary, 2 replicas')
    def openssl(*args):
        sp.run(['openssl',*args],check=True,cwd=work,stderr=sp.DEVNULL,env={**env,'TEST_PASS':secret})
    openssl('req','-x509','-newkey','rsa:2048','-nodes','-days','1','-subj','/CN=localhost',
        '-addext','subjectAltName=IP:127.0.0.1,DNS:localhost','-keyout','tls.key','-out','tls.crt')
    openssl('pkcs12','-export','-inkey','tls.key','-in','tls.crt','-out','tls.pfx','-passout','env:TEST_PASS')
    ctx=ssl.create_default_context(cafile=str(work/'tls.crt'))
    hosts=','.join(addr(pg(i)) for i in IDS)
    admin=secrets.token_hex(16)
    (work/'keys').mkdir()
    for n in (1,2):
        local=5301+n*10
        app=launch(f'app{n}',['dotnet','bin/Debug/net10.0/Hegu.MES.Api.dll'],ROOT/'src/Hegu.MES.Api',{
            'ASPNETCORE_URLS':f'https://{addr(local)};https://{addr(local+1)}',
            'MES_LOCAL_NETWORKS':HOST+'/32','MES_LOCAL_PORT':str(local),'MES_REMOTE_PORT':str(local+1),
            'MES_KEY_DIR':str(work/'keys'),'MES_KEY_CERT':str(work/'tls.pfx'),'MES_KEY_PASSWORD':secret,
            'ASPNETCORE_Kestrel__Certificates__Default__Path':str(work/'tls.pfx'),
            'ASPNETCORE_Kestrel__Certificates__Default__Password':secret,
            'MES_PASS_ADMIN':admin,'Logging__LogLevel__Default':'Warning',
            'MES_DB':f'Host={hosts};Username=postgres;Database=postgres;Password={pw};Timeout=3;Host Recheck Seconds=1;Timezone=Asia/Shanghai;SSL Mode=Disable'})
        apps.append(app)
        wait('应用启动',lambda:check(local,'/health/ready',ctx),18)
    apps.append(launch('haproxy',['haproxy','-db','-f',str(ROOT/'ops/ha-lab.cfg')]))
    def gateway():
        return all(check(port,'/health/ready',ctx) for port in (5341,5342))
    def business(phase):
        sp.run(['node','tests/drill.mjs',phase],env={**env,'MES_LAB':str(work),'MES_AUTO_LAB':'1',
            'NODE_EXTRA_CA_CERTS':str(work/'tls.crt'),'MES_PASS_ADMIN':admin},check=True,timeout=95)
    wait('HAProxy',gateway,12)
    business('load')
    start=time.monotonic()
    stop(apps[0])
    wait('应用故障切换',gateway)
    business('standby')
    print(f'应用故障至同入口业务验证完成 {time.monotonic()-start:.2f}s')
    # Lose one voter and fence the database on that host. Patroni owns election and promotion.
    stop(members[1])
    start=time.monotonic()
    agents[1].kill()
    agents[1].wait()
    sp.run(['pg_ctl','-D',str(work/'db1'),'-m','fast','-w','stop'],check=True,env=env)
    wait('多数派选主',lambda:sum(primary(i) for i in (2,3))==1)
    leader=next(i for i in (2,3) if primary(i))
    wait('新主同步备库',lambda:replicas(leader,1) and gateway())
    business('promoted')
    print(f'数据库故障至同入口业务验证完成 {time.monotonic()-start:.2f}s，新主 db{leader}')
    start_member(1)
    wait('仲裁恢复',lambda:check(client(1),'/health'))
    start_agent(1)
    wait('旧主重新加入',lambda:replicas(leader,2) and sql(1,'select pg_is_in_recovery()')=='t')
    assert sql(leader,"select count(*) from events where action='feed'")=='242'
    assert sql(leader,"select sum(qty)::int from allocations")=='58'
    print('PASS 3 voters, single writable primary, 2 streaming replicas, 242 feeds, 58 remaining')
    # Verify that a majority loss withdraws write service, even while both application and PG hosts are reachable.
    stop(members[1])
    stop(members[2])
    try:
        def read_only():
            return all(sql(i,'select pg_is_in_recovery()')=='t' for i in IDS)
        wait('失去多数派后撤销写入',read_only,65)
        try:
            if gateway():raise AssertionError('无仲裁时仍对外就绪')
        except OSError:pass
        print('PASS lost majority: all 3 PG instances are in recovery')
    finally:
        start_member(1)
        start_member(2)
    wait('多数派恢复',lambda:sum(primary(i) for i in IDS)==1,90)
    writer=next(i for i in IDS if primary(i))
    wait('三节点同步恢复',lambda:replicas(writer,2) and gateway())
    assert sql(writer,"select count(*) from events where action='feed'")=='242'
    print('PASS restored majority: single primary, both replicas streaming')
    sql(writer,"""insert into events(id,at,actor,device,action,note)
        select 'lab-history-'||n,now()-interval '1 day','lab','D01','partner','历史流水测试'
        from generate_series(1,100000) n""",60)
    business('history')


try:
    run()
finally:
    for proc in reversed(apps):stop(proc)
    for proc in agents.values():
        if proc.poll() is None:proc.terminate()
    for proc in agents.values():proc.wait(timeout=40)
    for i in IDS:
        if (work/f'db{i}'/'postmaster.pid').exists():
            sp.run(['pg_ctl','-D',str(work/f'db{i}'),'-m','fast','-w','stop'],env=env,check=True)
    for proc in members.values():stop(proc)
