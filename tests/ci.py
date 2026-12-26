import copy
from pathlib import Path
import os
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/'scripts'))
import ci
from approve import deploy


def sample():
    return dict(kind='scan', clients=30, seconds=30, replay=False, completed=30, rounds=30,
                expected=900, retries=90, errors=0, limits=ci.BASELINE, verdict='within-target',
                timing=dict(interrupted=False, elapsedMs=30000),
                latency=dict(samples=900,p95Ms=350,p99Ms=700,overRange=False))


class Gates(unittest.TestCase):
    def test_performance(self):
        ci.performance(sample())
        for path, value in [('latency.p95Ms',351), ('latency.p99Ms',701), ('errors',1),
                            ('latency.samples',899), ('timing.interrupted',True), ('timing.elapsedMs',100),
                            ('verdict','measured'), ('retries',89), ('replay',True), ('limits',None)]:
            data = sample()
            group, _, name = path.rpartition('.')
            (data[group] if group else data)[name] = value
            with self.subTest(path=path), self.assertRaises(ValueError):
                ci.performance(data)

    def test_no_ambient_configuration(self):
        from unittest.mock import patch
        with patch.dict(os.environ, MES_DB='secret', MES_TRACE_URL='external', FINANCE_TEST='1',
                        PGHOST='remote', BROWSER_TEST='0', HEGU_TEST_PORT='55437'):
            env = ci.environment()
            self.assertEqual('55447',env['HEGU_TEST_PORT'])
            self.assertTrue({'PGHOST','MES_DB','MES_TRACE_URL','FINANCE_TEST','BROWSER_TEST'}.isdisjoint(env))

    def test_missing_or_skipped(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            with self.assertRaises(ValueError):
                ci.test_counts(root)
            (root/'a.trx').write_text('<t><Counters total="2" passed="1"/></t>')
            with self.assertRaisesRegex(ValueError,'跳过'):
                ci.test_counts(root)

    def test_review(self):
        self.assertEqual(deploy.RELEASE_STEPS[8:16], ['weighing','process','lab','engine','bulk-stock','business','concurrency','observability'])
        self.assertEqual(ci.SUITES, deploy.RELEASE_STEPS[16:-1])
        report = dict(version=ci.VERSION,mode='release',status='passed',schema=deploy.checksum(b'x'),
                      artifacts={ci.PREFIX+'.tar.gz':'abc'}, recoveryRows=1,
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
                      steps=[dict(name=n,status='passed') for n in deploy.RELEASE_STEPS],
                      scan=ci.performance(sample()))
        deploy.validate_report(report,'abc',b'x')
        for mutation in [dict(industry={}),dict(rolloutReview={}),dict(rolloutRisk={}),dict(rollout={}),dict(expansion={}),dict(pilot={}),dict(reconciliation={}),dict(reconciliation=dict.fromkeys(deploy.BUSINESS_TABLES,0)),
                         dict(mode='check'),dict(schema='bad'),dict(status='failed'),
                         dict(steps=report['steps'][:-1]),dict(steps=list(reversed(report['steps'])))]:
            with self.assertRaises(SystemExit):
                deploy.validate_report({**report,**mutation},'abc',b'x')
        bad = copy.deepcopy(report)
        bad['steps'][4]['status'] = 'skipped'
        with self.assertRaises(SystemExit):
            deploy.validate_report(bad,'abc',b'x')


if __name__ == '__main__':
    unittest.main()
