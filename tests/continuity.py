"""Local filesystem invariants. No PostgreSQL server or operational secrets required."""
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'ops'))
import continuity as dr
import wal


class ArchiveTest(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name).resolve()
        self.remote=self.root/'wal'
        self.remote.mkdir()

    def test_archive_retry_and_diverged_timeline(self):
        for suffix in ('','.partial','.0011AABB.backup'):
            name='000000010000000000000006'+suffix
            source=self.root/name
            source.write_bytes(b'v1')
            wal.archive(source,name,self.remote)
            wal.archive(source,name,self.remote)
            source.write_bytes(b'v2')
            with self.assertRaises(ValueError):
                wal.archive(source,name,self.remote)
            self.assertEqual((self.remote/name).read_bytes(),b'v1')
        with self.assertRaises(ValueError):
            wal.archive(source,'../file',self.remote)

    def test_no_reuse_and_explicit_time_zone(self):
        base=self.root/'base'
        base.mkdir()
        with self.assertRaises(ValueError):
            dr.stage(base,self.remote,'point')
        with self.assertRaisesRegex(ValueError,'时区'):
            dr.stage(base,self.root/'new',instant='2025-01-01T00:00:00')
        with self.assertRaisesRegex(ValueError,'名称'):
            dr.stage(base,self.root/'new',name="a'\n")
        with self.assertRaises(ValueError):
            dr.separate(base,self.root)
        self.assertFalse((self.root/'new').exists())

    def test_no_symlink_or_credential_in_snapshot(self):
        (self.remote/'mes.dump').symlink_to(self.root/'data')
        with self.assertRaises(ValueError):
            dr.inventory(self.remote)
        (self.remote/'mes.dump').unlink()
        (self.remote/'secret.pfx').touch()
        with self.assertRaises(ValueError):
            dr.inventory(self.remote)

    def test_tainted_environment_does_not_select_restore_target(self):
        with patch.dict(os.environ,dict(MES_DR_PORT='55448',MES_DR_USER='tester',
             MES_DR_PASSFILE='/private/pass',PGHOSTADDR='not-local',PGSERVICE='external',
             PGOPTIONS='source',PGDATABASE='real',MES_DB='prod',PGPASSWORD='test')):
            env=dr.isolated()
            self.assertEqual((env['PGHOST'],env['PGDATABASE']),('127.0.0.1','postgres'))
            self.assertTrue({'PGHOSTADDR','PGPASSWORD','PGSERVICE','PGOPTIONS','MES_DB'}.isdisjoint(env))


if __name__=='__main__':
    unittest.main()
