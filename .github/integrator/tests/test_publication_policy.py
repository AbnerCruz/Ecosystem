"""Offline tests of the common GitHub release gate, including direct shell paths."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('lifecycle', Path(__file__).parents[1] / 'lifecycle.py')
life = importlib.util.module_from_spec(spec)
spec.loader.exec_module(life)


class PublicationPolicy(unittest.TestCase):
    def test_explicit_modes_do_not_depend_on_product_name(self):
        for name in ('institution', 'new-app', 'lunet2d', 'urbe'):
            for mode in ('manual', 'vps-only'):
                cfg = {name: {'publication': mode, 'tagPrefix': name + '-account-v'}}
                with self.subTest(name=name, mode=mode), patch.object(life, 'config', return_value=cfg):
                    self.assertEqual(life.publication_mode(name), mode)

    def test_no_implicit_or_explicit_github_route_for_account_channels(self):
        public = life.config()['lunet2d']
        for name, cfg in [
            ('institution', {'tagPrefix': 'institution-account-v'}),
            ('new-app', {'publication': 'automatic', 'tagPrefix': 'new-app-account-v'}),
            ('urbe', dict(life.config()['urbe'], publication='automatic')),
            ('lunet2d', dict(public, tagPrefix='lunet2d-account-v')),
            ('lunet2d', dict(public, workflow='lunet2d-account-unsigned.yml')),
            ('lunet2d', dict(public, publication=None)),
            ('lunet2d', dict(public, publication='autmoatic')),
            ('new-app', dict(public, tagPrefix='new-app-v')),
        ]:
            with self.subTest(name=name, cfg=cfg), patch.object(life, 'config', return_value={name: cfg}):
                with self.assertRaises(ValueError):
                    life.publication_mode(name)

    def test_legacy_projects_preserve_their_routes(self):
        for name in ('lunet2d', 'ecosystem-ai', 'atlas-forge', 'math-authoring', 'tabletop-rpg'):
            with self.subTest(name=name):
                self.assertEqual(life.publication_mode(name), 'automatic')

    def test_new_account_versions_advance_without_queue_entries_or_stage_changes(self):
        for mode in ('manual', 'vps-only'):
            with self.subTest(mode=mode), TemporaryDirectory() as temp:
                root = Path(temp)
                product = 'institution'
                cfg = dict(publication=mode, versionFile='apps/institution/VERSION',
                           versionCodeFile='apps/institution/CODE', format='text', tagPrefix='institution-account-v')
                release = root / cfg['versionFile']
                code = root / cfg['versionCodeFile']
                release.parent.mkdir(parents=True)
                release.write_text('1.2.3\n')
                code.write_text('11\n')
                with patch.object(life, 'config', return_value={product: cfg}), \
                     patch.object(life, 'git', side_effect=['1.2.3', '11']):
                    plans, owner = life.prepare(root, 'base', 'head', ['apps/institution/src/Edit.cs'])
                self.assertEqual((plans, owner), ([], False))
                self.assertEqual((release.read_text().strip(), code.read_text().strip()), ('1.2.4', '12'))
                self.assertFalse((root / 'docs/distribution/release-queue').exists())

    def test_ambiguous_policy_has_no_dispatch_authority(self):
        with TemporaryDirectory() as tmp, patch.object(life, 'ROOT', Path(tmp)):
            path = life.ROOT / life.CONFIG
            path.parent.mkdir(parents=True)
            path.write_text('{"products":{"institution":{"publication":"manual","publication":"automatic"}}}')
            with self.assertRaises(ValueError):
                life.config()

    def test_transition_only_blocks_the_product_that_moved(self):
        old = life.config()
        new = {**old, 'lunet2d': dict(old['lunet2d'], publication='vps-only')}
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            for key in ('versionFile', 'versionCodeFile'):
                path = old['lunet2d'][key]
                (root / path).parent.mkdir(parents=True, exist_ok=True)
                (root / path).write_bytes((life.ROOT / path).read_bytes())

            def git(command, obj, **kwargs):
                self.assertEqual(command, 'show')
                path = obj.split(':', 1)[1]
                return json.dumps({'products': new}) if path == life.CONFIG else (life.ROOT / path).read_text()

            with patch.object(life, 'git', side_effect=git):
                plans, _ = life.prepare(root, 'base', 'head', [life.CONFIG, 'apps/lunet2d/src/Edit.cs'])
            self.assertEqual(plans, [])
            self.assertFalse((root / 'docs/distribution/release-queue').exists())

    def test_reconciliation_ignores_private_intents_before_any_network_call(self):
        for trusted, combined in [('manual', 'manual'), ('vps-only', 'automatic'),
                                  ('automatic', 'manual'), ('automatic', 'vps-only')]:
            cfg = life.config()
            after = {'products': {'lunet2d': dict(cfg['lunet2d'], publication=combined)}}
            cfg['lunet2d']['publication'] = trusted

            def git(command, *args, **kwargs):
                if command == 'ls-tree':
                    return 'docs/distribution/release-queue/lunet2d/1.0.0.json'
                self.assertEqual(command, 'show')
                if args[0].endswith(':' + life.CONFIG):
                    return json.dumps(after)
                return json.dumps(dict(product='lunet2d', version='1.0.0', tag='lunet2d-v1.0.0',
                                       workflow='lunet2d-release.yml'))

            with self.subTest(trusted=trusted, combined=combined), patch.object(life, 'config', return_value=cfg), \
                 patch.object(life, 'git', side_effect=git), patch.object(life.subprocess, 'run') as network, \
                 patch.object(sys, 'argv', ['lifecycle.py', 'dispatch', '--repo', 'test/repo', '--sha', 'merged']):
                life.main()
                network.assert_not_called()

    def test_reconcile_rejects_an_intent_relabelled_to_publish_as_another_app(self):
        good = dict(product='lunet2d', version='1.0.0', tag='lunet2d-v1.0.0', workflow='lunet2d-release.yml')
        for path, intent in [
            ('institution', good),
            ('lunet2d', dict(good, tag='institution-account-v1.0.0')),
            ('lunet2d', dict(good, workflow='institution-account-unsigned.yml')),
        ]:
            writes = [f'docs/distribution/release-queue/{path}/1.0.0.json', json.dumps(intent)]
            with self.subTest(path=path, intent=intent), patch.object(life, 'git', side_effect=writes), \
                 patch.object(life.subprocess, 'run') as network, \
                 patch.object(sys, 'argv', ['lifecycle.py', 'dispatch', '--repo', 'test/repo']):
                with self.assertRaises(ValueError):
                    life.main()
                network.assert_not_called()

    def test_read_policy_at_the_staged_merge_cannot_accept_null_or_use_working_copy(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            life.git('init', '-q', cwd=root)
            policy = root / life.CONFIG
            policy.parent.mkdir(parents=True)
            policy.write_text('{"products":null}')
            life.git('add', life.CONFIG, cwd=root)
            policy.write_text(json.dumps({'products': life.config()}))
            with self.assertRaises(ValueError):
                life.revision_config('', root)
            life.git('add', life.CONFIG, cwd=root)
            self.assertEqual(life.revision_config('', root), life.config())

    def test_direct_shell_dispatch_uses_trusted_and_combined_policy(self):
        # Use real Git commits and the shipped shell selectors, with no credential or remote.
        folder = Path(__file__).parents[1]
        shell = (folder / 'integrate.sh').read_text().split('case "${1:-}" in')[0]
        with TemporaryDirectory() as temp:
            root = Path(temp)
            script = root / '.github/integrator/lifecycle.py'
            script.parent.mkdir(parents=True)
            script.write_bytes((folder / 'lifecycle.py').read_bytes())
            policy = root / life.CONFIG
            policy.parent.mkdir(parents=True)
            app = root / 'apps/lunet2d/src/Edit.cs'
            app.parent.mkdir(parents=True)
            def commit(cfg, content):
                policy.write_text(json.dumps({'products': cfg}))
                app.write_text(content)
                life.git('add', '.', cwd=root)
                life.git('-c', 'user.name=Fixture', '-c', 'user.email=test@example.invalid',
                         'commit', '-qm', 'fixture', cwd=root)
                return life.git('rev-parse', 'HEAD', cwd=root)
            life.git('init', '-q', cwd=root)
            cfg = life.config()
            base = commit(cfg, 'a')
            for i, (trusted, combined) in enumerate([('automatic', 'automatic'), ('vps-only', 'automatic'),
                                                     ('automatic', 'manual'), ('manual', 'manual')]):
                with self.subTest(trusted=trusted, combined=combined):
                    cfg['lunet2d']['publication'] = combined
                    new = commit(cfg, str(i))
                    cfg['lunet2d']['publication'] = trusted
                    policy.write_text(json.dumps({'products': cfg}))
                    observed = subprocess.check_output(['bash', '-c', shell +
                        '\ngh() { echo "$@"; }\ndispatch_lunet_release\ndispatch_urbe_csharp_release\n'],
                        cwd=root, text=True, env={'PATH': os.environ['PATH'], 'GITHUB_REPOSITORY': 'test/repo',
                                                 'MAIN': base, 'COMBINED': new})
                    expected = ('workflow run lunet2d-release.yml --repo test/repo --ref main -f source_sha='
                                + new + '\n') if trusted == combined == 'automatic' else ''
                    self.assertEqual(observed, expected)
