"""Exercise the real coordinator and admissions, with no network, signing or deployment."""
import base64
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[3]
KIT = ROOT / "tools/numa-return"
sys.path.insert(0, str(KIT))
import dispatch as d
import single
a = d.a
spec = importlib.util.spec_from_file_location('wake_lifecycle', ROOT / '.github/integrator/lifecycle.py')
life = importlib.util.module_from_spec(spec)
spec.loader.exec_module(life)
SHA = 'a'*40
BASE = 'b'*40
BOT = {'id': a.BOT}
REPO = {'id': a.n.pull.SOURCE_ID}


def run(name, rid, title, **fields):
    row = dict(id=rid, head_sha=SHA, head_branch='main', run_attempt=1, repository=REPO,
               head_repository=REPO, actor=BOT, triggering_actor=BOT, event='workflow_dispatch',
               path='.github/workflows/'+name, display_title=title, status='completed', conclusion='success')
    return {**row, **fields}


def listing(*rows):
    return dict(total_count=len(rows), workflow_runs=list(rows))


class Wake(unittest.TestCase):
    def setUp(self):
        i = dict(base=BASE, expires=int(time.time())+3600, versionCode='2000089', versionName='2.0.3',
                 previous=a.PREDECESSOR, previous_generation=1, mode=a.MODE, notes='test',
                 assetlinks_sha256='1'*64, transfer_certificate=base64.b64encode(b'fixture').decode(),
                 return_cert_sha256='2'*64, environment_id=a.ENV_ID)
        self.i = i
        self.seal = a.n.seal(i)
        self.init = run(a.PARENT, 10, 'Numa wake '+SHA+' checks')
        self.pack = run(a.BUILD, 20, 'Numa 10 '+self.seal)
        self.follow = run(a.PARENT, 30, 'Numa wake '+SHA+' 20')
        self.receiver = run(a.PROMOTE, 40, 'Numa 30 '+self.seal, status='in_progress', conclusion=None)
        self.rows = {a.BUILD: [], a.PROMOTE: [], **{k:[run(k,n,k)] for n,k in enumerate(a.CHECKS,1)}}
        self.api_rows = {f'runs/{r["id"]}':r for r in (self.init,self.pack,self.follow,self.receiver)}
        for parent,child in ((10,20),(30,40)):
            self.api_rows[f'runs/{parent}/artifacts'] = dict(artifacts=[dict(
                name=f'numa-dispatch-{child}-{self.seal}',expired=False)])
        self.api_rows['runs/20/artifacts'] = dict(total_count=2,artifacts=[
            dict(id=53,expired=False,name=f'numa-account-transfer-{SHA}-1',
                 size_in_bytes=12000,digest='sha256:'+'d'*64),
            dict(expired=False,name='numa-hashes-'+'e'*64+'-'+'f'*64)])
        self.head = SHA

    def api(self, key):
        for name,rows in self.rows.items():
            if key == f'workflows/{name}/runs?head_sha={SHA}&branch=main&per_page=100':
                return listing(*rows)
        return self.api_rows[key]

    def get(self, key):
        if key.startswith('/actions/'):
            return self.api(key[9:])
        raw = json.dumps(self.i).encode()
        return {'/git/ref/heads/main':dict(object=dict(sha=self.head)),
                '/git/commits/'+SHA:dict(sha=SHA,parents=[dict(sha=BASE)],message='Integration-Main: '+BASE),
                '/contents/'+a.NEXT+'?ref='+SHA:dict(type='file',path=a.NEXT,encoding='base64',
                    content=base64.b64encode(raw).decode(),size=len(raw)),
                '/environments/'+a.ENV:dict(id=a.ENV_ID,name=a.ENV,can_admins_bypass=False,
                    deployment_branch_policy=dict(protected_branches=False,custom_branch_policies=True),
                    protection_rules=[dict(type='required_reviewers',prevent_self_review=True,
                        reviewers=[dict(type='User',reviewer=dict(id=a.OWNER))])])}[key]

    def plan(self, parent, trigger):
        with patch.dict(parent, status='in_progress', conclusion=None):
            return d.plan(self.get,SHA,parent['id'],self.seal,lambda i,full: True,trigger)

    def test_two_receipts_without_notifications_or_schedule(self):
        self.assertTrue(d.wait_wake(self.get,SHA,'',self.i['expires']))
        self.assertEqual(self.plan(self.init,'')[0],a.BUILD)
        self.rows[a.BUILD] = [self.pack]
        self.assertFalse(d.wait_wake(self.get,SHA,'',self.i['expires']))
        self.assertTrue(d.wait_wake(self.get,SHA,'20',self.i['expires']))
        self.assertEqual(self.plan(self.follow,'20'),(a.PROMOTE,
            dict(coordinator='30',intent=self.seal,main_sha=SHA)))
        self.rows[a.PROMOTE] = [self.receiver]
        self.assertEqual(a.child(self.api,a.PROMOTE,SHA,self.i,False),self.receiver)
        self.assertFalse(d.wait_wake(self.get,SHA,'20',self.i['expires']))
        self.assertIsNone(self.plan(self.follow,'20'))
        env = dict(GITHUB_SHA=SHA,GITHUB_RUN_ID='40',ENVIRONMENT_ID=str(a.ENV_ID),INTENT=self.seal,
                   GITHUB_RUN_ATTEMPT='1',EXPECTED_MAIN=SHA,COORDINATOR='30',GITHUB_ACTOR_ID=str(a.BOT))
        with patch.object(a.n.pull,'api',side_effect=lambda path,t:self.get(path[len(a.REPO):])), \
             patch.object(d.promotion,'channel',return_value=True):
            self.assertEqual(single.admitted(env,'test',None)[1]['run_id'],20)
            with patch.dict(self.api_rows,{'runs/40/approvals':[]}):
                with self.assertRaises(ValueError):
                    single.admitted(env,'test',{})

    def test_wrong_wake_source_fails_closed(self):
        self.rows[a.BUILD] = [self.pack]
        for change in [dict(actor={'id':99}),dict(triggering_actor={'id':99}),dict(run_attempt=2),
                       dict(display_title='Numa wake '+BASE+' 20'),dict(display_title='Numa wake '+SHA+' checks'),
                       dict(head_sha=BASE),dict(head_repository={'id':2}),dict(event='push')]:
            with self.subTest(change=change),patch.dict(self.follow,change),self.assertRaises(ValueError):
                self.plan(self.follow,'20')
        for change in [dict(actor={'id':99}),dict(triggering_actor={'id':99}),dict(run_attempt=2),
                       dict(conclusion='failure'),dict(path='.github/workflows/'+a.CHECKS[0])]:
            with self.subTest(change=change),patch.dict(self.pack,change),self.assertRaises(ValueError):
                self.plan(self.follow,'20')
        with patch.dict(self.init,actor={'id':a.OWNER},triggering_actor={'id':a.OWNER}), self.assertRaises(ValueError):
            self.plan(self.init,'')

    def test_receipt_and_protected_actor_must_match(self):
        self.rows[a.BUILD] = [self.pack]
        with patch.dict(self.follow,actor={'id':a.OWNER},triggering_actor={'id':a.OWNER}):
            self.assertEqual(self.plan(self.follow,'20')[0],a.PROMOTE)
        with patch.dict(self.api_rows['runs/10/artifacts']['artifacts'][0],expired=True),self.assertRaises(ValueError):
            self.plan(self.follow,'20')
        with patch.dict(self.pack,display_title='Numa 10 '+'0'*64),self.assertRaises(ValueError):
            self.plan(self.follow,'20')

    def test_timeout_revocation_and_ambiguous_build(self):
        for rid in ['0','1/../','20 ','-1','1'*21]:
            with self.assertRaises(ValueError):
                d.wait_wake(self.get,SHA,rid,self.i['expires'])
        with self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'20',0)
        self.rows[a.BUILD] = [self.pack,self.pack]
        with self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'20',self.i['expires'])
        self.rows[a.BUILD] = [self.pack]
        with self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'21',self.i['expires'])
        with patch.object(a.n.time,'sleep'),patch.dict(self.pack,status='in_progress',conclusion=None),self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'20',self.i['expires'],attempts=2)
        self.head = BASE
        with self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'20',self.i['expires'])

    def test_delay_and_failed_check(self):
        check=self.rows[a.CHECKS[0]][0]
        check.update(status='in_progress',conclusion=None)
        def done(_):
            check.update(status='completed',conclusion='success')
        with patch.object(a.n.time,'sleep',side_effect=done) as sleep:
            self.assertTrue(d.wait_wake(self.get,SHA,'',self.i['expires']))
            sleep.assert_called_once()
        check.update(conclusion='failure')
        with self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'',self.i['expires'])

    def test_missing_indexed_build_and_check_replay(self):
        with patch.object(a.n.time,'sleep') as pause,self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'20',self.i['expires'])
        self.assertEqual(pause.call_count,2)
        with patch.dict(self.pack,head_sha=BASE),patch.object(a.n.time,'sleep') as pause,self.assertRaises(ValueError):
            d.wait_wake(self.get,SHA,'20',self.i['expires'])
        pause.assert_not_called()
        for key in a.CHECKS:
            for change in (dict(run_attempt=2),dict(triggering_actor={'id':99}),
                           dict(head_repository={'id':99}),dict(head_sha=BASE)):
                with self.subTest(key=key,change=change),patch.dict(self.rows[key][0],change),self.assertRaises(ValueError):
                    self.plan(self.init,'')

    def test_no_second_wake_on_timeout(self):
        with patch.object(life,'git',return_value=a.NEXT),patch('builtins.print') as warn, \
             patch.object(life.subprocess,'run',side_effect=subprocess.TimeoutExpired('gh',30)) as invoke:
            life.wake_numa('AbnerCruz/Ecosystem',SHA)
            invoke.assert_called_once()
            warn.assert_called_once()

    def test_schedule_and_completion_still_work(self):
        with patch.dict(self.init,event='schedule',display_title='release-reconcile'):
            self.assertEqual(self.plan(self.init,'')[0],a.BUILD)
        self.rows[a.BUILD]=[self.pack]
        with patch.dict(self.follow,event='workflow_run',display_title='Numa after 20'):
            self.assertEqual(self.plan(self.follow,'20')[0],a.PROMOTE)

    def test_integrator_only_changed_intent(self):
        with patch.object(life,'git',return_value=''),patch.object(life.subprocess,'run') as invoke:
            life.wake_numa('AbnerCruz/Ecosystem',SHA)
            invoke.assert_not_called()
        with patch.object(life,'git',return_value=a.NEXT),patch.object(life.subprocess,'run') as invoke:
            invoke.return_value.returncode = 0
            life.wake_numa('AbnerCruz/Ecosystem',None)
            life.wake_numa('other/fork',SHA)
            invoke.assert_not_called()
            life.wake_numa('AbnerCruz/Ecosystem',SHA)
            self.assertEqual(invoke.call_args.args[0],['gh','workflow','run',a.PARENT,'--repo','AbnerCruz/Ecosystem',
                                                    '--ref','main','-f','numa_source='+SHA])

    def test_integrator_diff_and_unconfirmed_wake(self):
        with tempfile.TemporaryDirectory() as folder,patch.object(life,'ROOT',Path(folder)):
            def git(*args):
                return life.git('-c','user.name=Numa Test','-c','user.email=test@example.invalid',*args)
            git('init','-q')
            git('commit','--allow-empty','-qm','base')
            path = Path(folder,a.NEXT)
            path.parent.mkdir(parents=True)
            for action in ('add','unchanged','modify','delete'):
                if action == 'delete':
                    path.unlink()
                elif action != 'unchanged':
                    path.write_text(action)
                git('add','-A')
                git('commit','--allow-empty','-qm',action)
                revision = git('rev-parse','HEAD')
                original = life.subprocess.run
                calls = []
                def runner(cmd,**kwargs):
                    if cmd[0]=='git':
                        return original(cmd,**kwargs)
                    calls.append(cmd)
                    return subprocess.CompletedProcess(cmd,1)
                with patch.object(life.subprocess,'run',side_effect=runner),patch('builtins.print') as warn:
                    life.wake_numa('AbnerCruz/Ecosystem',revision)
                    expected = int(action in ('add','modify'))
                    self.assertEqual(len(calls),expected)
                    self.assertEqual(warn.call_count,expected)

    def test_one_follow_up_only_and_keep_receipt_on_error(self):
        text = (ROOT/'.github/workflows'/a.PARENT).read_text()
        body = text.split('Follow this build even when workflow_run is lost')[1]
        self.assertIn("if: steps.dispatch.outputs.build != ''",body)
        self.assertLess(text.index('uses: actions/upload-artifact'),text.index('Follow this build'))
        script = body.split('run: |\n')[1]
        with tempfile.TemporaryDirectory() as folder:
            fake = Path(folder,'gh')
            fake.write_text('#!/bin/sh\necho "$*" >> calls\nexit 1\n')
            fake.chmod(0o700)
            env = dict(PATH=folder+os.pathsep+os.defpath,GITHUB_REPOSITORY='AbnerCruz/Ecosystem',GITHUB_SHA=SHA)
            def execute(rid):
                return subprocess.run(['bash','-c',script],cwd=folder,env=dict(env,BUILD=rid),
                                      text=True,capture_output=True)
            self.assertNotEqual(execute("20 && false").returncode,0)
            result = execute("20")
            self.assertEqual(result.returncode,0)
            self.assertIn("::warning::",result.stdout)
            self.assertEqual(Path(folder,'calls').read_text().splitlines(),[
                'workflow run release-reconcile.yml --repo AbnerCruz/Ecosystem --ref main -f numa_source='+SHA+
                ' -f numa_build=20'])

    def test_definition_and_pins(self):
        def seal(names):
            return hashlib.sha256(''.join(hashlib.sha256((KIT/(f+'.py')).read_bytes()).hexdigest()+'  '+f+'.py\n'
                                         for f in names.split()).encode()).hexdigest()
        source = ROOT / '.github/workflows'
        wake = (source / a.PARENT).read_text()
        promote = (source / a.PROMOTE).read_text()
        self.assertIn(seal('approval authorization dispatch numa promotion pull sign'),wake)
        self.assertEqual(promote.count('pin='+seal('approval authorization job numa promotion pull recipient sign single')),4)
        self.assertIn('numa_build=',wake)
        self.assertIn("inputs.numa_source == github.sha",wake)
        self.assertIn('group: numa-account-dispatch',wake)
        self.assertIn('queue: max',wake)
        self.assertIn("needs.retry.result == 'success'",wake)
        self.assertIn('environment: numa-account-promotion',promote)
        self.assertNotIn('actions: write',promote)

if __name__ == '__main__':
    unittest.main()
