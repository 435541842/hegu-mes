#!/usr/bin/env python3
"""PostgreSQL 17 WAL archive_command and fresh physical baseline on a mounted recovery volume."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


def hash_file(path):
    hash_value = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda:stream.read(1024*1024),b''):
            hash_value.update(block)
    return hash_value.digest()


def flush_dir(path):
    fd = os.open(path,os.O_RDONLY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def archive(source, name, directory):
    if not re.fullmatch(r'(?:[0-9A-F]{24}(?:\.partial|\.[0-9A-F]{8}\.backup)?|[0-9A-F]{8}\.history)',name):
        raise ValueError('非法归档名')
    if source.name!=name or source.is_symlink() or not source.is_file() or directory.is_symlink():
        raise ValueError('无效归档源或目录')
    target=directory/name
    with tempfile.NamedTemporaryFile(dir=directory) as part:
        with source.open('rb') as stream:
            shutil.copyfileobj(stream,part,length=1024*1024)
        part.flush()
        os.fsync(part.fileno())
        # Hard-link publication never replaces an earlier archive, even with concurrent writers.
        try:
            os.link(part.name,target)
        except FileExistsError:
            if target.is_symlink() or not target.is_file() or hash_file(Path(part.name))!=hash_file(target):
                raise ValueError('同名 WAL 内容冲突，拒绝覆盖')
    flush_dir(directory)


def base(destination):
    if destination.exists() or destination.is_symlink() or not destination.is_absolute():
        raise ValueError('基线目录必须是新的绝对路径')
    if subprocess.check_output(['psql','-XAtqw','-v','ON_ERROR_STOP=1','-c',
         "select current_setting('server_version_num')::int/10000=17 and not exists(select from pg_tablespace where spcname not in ('pg_default','pg_global'))"],text=True).strip()!='t':
        raise ValueError('仅支持 PostgreSQL 17 内置表空间')
    with tempfile.TemporaryDirectory(dir=destination.parent) as root:
        subprocess.run(['pg_basebackup','-w','-D',root,'-X','stream','--manifest-checksums=SHA256',
                        '--checkpoint='+('fast' if os.getenv('MES_DR_FAST_CHECKPOINT')=='1' else 'spread')],check=True)
        subprocess.run(['pg_verifybackup',root],check=True)
        Path(root).rename(destination)
        flush_dir(destination.parent)


if __name__=='__main__':
    os.umask(0o077)
    cli=argparse.ArgumentParser()
    mode=cli.add_subparsers(dest='op',required=True)
    wal=mode.add_parser('archive')
    wal.add_argument('source',type=Path)
    wal.add_argument('name')
    wal.add_argument('directory',type=Path)
    mode.add_parser('base').add_argument('destination',type=Path)
    args=cli.parse_args()
    if args.op=='base':
        base(args.destination)
    else:
        archive(args.source,args.name,args.directory)

