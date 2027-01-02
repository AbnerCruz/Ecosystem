"""Exercise the actual publication guard against a disposable local remote. No token or network."""
import json
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest


ROOT = Path(__file__).resolve().parents[3]
CONFIG = 'docs/distribution/automatic-releases.json'
GATE = '.github/integrator/legacy_release.py'
CONTROL = '.github/integrator/lifecycle.py'
ROUTES = {
    'lunet2d': 'lunet2d-release.yml',
    'ecosystem-ai': 'ecosystem-ai-release.yml',
    'atlas-forge': 'product-package-release.yml',
    'math-authoring': 'product-package-release.yml',
    'tabletop-rpg': 'product-package-release.yml',
}


class LegacyRelease(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.repo = self.root / 'repo'
        self.repo.mkdir()
        self.git('init', '-q', '-b', 'main')
        self.git('remote', 'add', 'origin', str(self.repo))
        for path in (CONTROL, GATE, CONFIG):
            file = self.repo / path
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes((ROOT / path).read_bytes())
        self.base = self.commit()

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.repo, text=True).strip()

    def commit(self, app='lunet2d', **changes):
        config = json.loads((ROOT / CONFIG).read_text())
        config['products'][app].update(changes)
        (self.repo / CONFIG).write_text(json.dumps(config))
        self.git('add', '.')
        self.git('-c', 'user.name=Fixture', '-c', 'user.email=fixture@example.invalid',
                 'commit', '-qm', 'fixture', '--allow-empty')
        return self.git('rev-parse', 'HEAD')

    def route(self, expected, app='lunet2d', source=None, workflow=None, name=None, **extra):
        source = source or self.base
        workflow = workflow or self.base
        self.git('checkout', '-q', '--detach', source)
        name = name or ROUTES.get(app, 'product-package-release.yml')
        env = dict(PATH=os.environ['PATH'], GIT_ALLOW_PROTOCOL='file', GITHUB_REPOSITORY='example/repo',
                   GITHUB_WORKFLOW_REF='example/repo/.github/workflows/'+name+'@refs/heads/main',
                   GITHUB_REF='refs/heads/main', GITHUB_SHA=workflow, GITHUB_WORKFLOW_SHA=workflow,
                   SOURCE_SHA=source, PRODUCT=app)
        env.update(extra)
        command = 'git show "$GITHUB_WORKFLOW_SHA:' + GATE + '" | python3 -ISB - "$PRODUCT" "$SOURCE_SHA"'
        result = subprocess.run(['bash', '-eo', 'pipefail', '-c', command], env=env, cwd=self.repo,
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        if expected is None:
            self.assertNotEqual(result.returncode, 0, result)
            self.assertNotIn('publish=true', result.stdout)
        else:
            self.assertEqual(result.returncode, 0, result)
            self.assertEqual(result.stdout, 'publish='+str(expected).lower()+'\n')
        self.git('checkout', '-q', 'main')

    def test_all_five_routes_stay_available(self):
        for name in ROUTES:
            with self.subTest(name=name):
                self.route(True, name)

    def test_historical_dispatch_and_delayed_push_consult_live_main(self):
        for mode in ('manual', 'vps-only'):
            with self.subTest(mode=mode):
                live = self.commit(publication=mode)
                self.route(False)
                self.route(False, workflow=live)
                self.route(False, source=live, workflow=live)
                self.route(True, 'ecosystem-ai', workflow=live)

    def test_old_private_source_cannot_publish_even_after_public_reactivation(self):
        for mode in ('manual', 'vps-only'):
            old = self.commit('atlas-forge', publication=mode)
            newest = self.commit()
            self.route(False, 'atlas-forge', old, newest)
            self.route(False, 'atlas-forge', self.base, old)

    def test_failed_refresh_non_main_workflow_wrong_checkout_and_unknown_paths_deny(self):
        self.route(None, GITHUB_REF='refs/heads/topic')
        self.route(None, GITHUB_WORKFLOW_REF='example/repo/.github/workflows/lunet2d-release.yml@refs/heads/topic')
        self.route(None, GITHUB_SHA='f'*40)
        self.route(None, SOURCE_SHA='refs/heads/main')
        self.route(None, SOURCE_SHA='b'*40)
        self.route(None, name='product-package-release.yml')
        self.route(None, 'institution')
        self.git('remote', 'remove', 'origin')
        self.route(None)

    def test_changed_tag_namespace_or_workflow_is_not_the_same_route(self):
        for change in (dict(workflow='other.yml'), dict(tagPrefix='lunet2d-account-v')):
            self.commit(**change)
            self.route(False)

    def test_workflow_edit_alone_does_not_reissue_a_version(self):
        for product in ('lunet2d', 'ecosystem-ai'):
            file = self.repo / '.github/workflows' / ROUTES[product]
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text('first')
            workflow_only = self.commit()
            self.route(False, product, workflow_only, workflow_only)
            file.write_text('second')
            app = self.repo / 'apps' / product / 'src/Change.cs'
            app.parent.mkdir(parents=True)
            app.write_text('change')
            update = self.commit()
            self.route(True, product, update, update)

    def test_duplicate_keys_in_live_policy_abort(self):
        cfg = self.repo / CONFIG
        cfg.write_text(cfg.read_text().replace('"lunet2d":', '"lunet2d": {}, "lunet2d":'))
        self.git('-c', 'user.name=Fixture', '-c', 'user.email=fixture@example.invalid', 'commit', '-qam', 'duplicate')
        self.route(None)

    def test_obsolete_source_cannot_supply_the_guard_or_lifecycle(self):
        (self.repo / CONTROL).write_text('raise AssertionError("old release code executed")')
        (self.repo / GATE).unlink()
        old = self.commit()
        for path in (CONTROL, GATE):
            (self.repo / path).write_bytes((ROOT / path).read_bytes())
        self.route(True, source=old, workflow=self.commit())

    def test_exact_workflow_commands_abort_before_creation_on_late_transition(self):
        for app, name in ROUTES.items():
            with self.subTest(product=app):
                self.commit()
                yaml = (ROOT / '.github/workflows' / name).read_text()
                start, finish = [line.strip() for line in yaml.splitlines()
                                 if 'git show "$GITHUB_WORKFLOW_SHA:' + GATE in line]
                runtime = self.repo / 'apps' / app
                runtime.mkdir(parents=True, exist_ok=True)
                output = self.root / 'result'
                env = dict(PATH=os.environ['PATH'], GIT_ALLOW_PROTOCOL='file', GITHUB_REPOSITORY='example/repo',
                           GITHUB_WORKFLOW_REF='example/repo/.github/workflows/'+name+'@refs/heads/main',
                           GITHUB_REF='refs/heads/main', GITHUB_SHA=self.base, GITHUB_WORKFLOW_SHA=self.base,
                           SOURCE_SHA=self.base, PRODUCT=app, GITHUB_OUTPUT=str(output))

                def run(script):
                    return subprocess.run(['bash', '-euo', 'pipefail', '-c', script], env=env,
                                          cwd=runtime, text=True, capture_output=True)

                self.git('checkout', '-q', '--detach', self.base)
                output.write_text('')
                self.assertEqual(run(start).returncode, 0)
                self.assertEqual(output.read_text(), 'publish=true\n')
                probe = finish + '\necho reached-create'
                self.assertEqual(run(probe).stdout, 'reached-create\n')
                self.git('checkout', '-q', 'main')
                self.commit(app, publication='vps-only')
                self.git('checkout', '-q', '--detach', self.base)
                denied = run(probe)
                self.assertNotEqual(denied.returncode, 0)
                self.assertNotIn('reached-create', denied.stdout)
                self.git('checkout', '-q', 'main')

    def test_workflows_guard_artifacts_and_check_again_next_to_release(self):
        for name in set(ROUTES.values()):
            with self.subTest(name=name):
                workflow = (ROOT / '.github/workflows' / name).read_text()
                self.assertIn("github.ref == 'refs/heads/main'", workflow)
                self.assertEqual(workflow.count('gh release create'), 1)
                self.assertIn('id: route', workflow)
                self.assertIn('>> "$GITHUB_OUTPUT"', workflow)
                self.assertIn('publish == \'true\'', workflow)
                self.assertEqual(workflow.count('git show "$GITHUB_WORKFLOW_SHA:'+GATE+'"'), 2)
                before = workflow.split('gh release create')[0].splitlines()
                self.assertIn('publish=true', before[-2])
                self.assertIn('python3 -ISB -', before[-2])
                if 'uses: actions/upload-artifact' in workflow:
                    self.assertIn("if: github.event_name == 'pull_request' || needs.test.outputs.publish == 'true'", workflow)
                    self.assertIn("if: needs.test.outputs.publish == 'true' && github.ref == 'refs/heads/main'", workflow)
                else:
                    self.assertIn("if: steps.route.outputs.publish == 'true'", workflow)
                    self.assertNotIn('GH_TOKEN:', workflow.split(' - name: Publish the checked package')[0])


if __name__ == '__main__':
    unittest.main()
