"""Check a legacy release from the workflow revision. Never import the historical checkout."""
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory


def git(*args):
    return subprocess.check_output(['git', *args], text=True).strip()


def allowed(product, source):
    workflow = os.environ['GITHUB_WORKFLOW_SHA']
    if (os.environ['GITHUB_REF'] != 'refs/heads/main' or workflow != os.environ['GITHUB_SHA']
            or not all(re.fullmatch('[a-f0-9]{40}', sha) for sha in (source, workflow))
            or git('rev-parse', 'HEAD') != source):
        raise ValueError('Expected the integrated source and a workflow on main')
    git('merge-base', '--is-ancestor', source, workflow)

    # Only the integrated workflow's own revision can supply the trusted Python module.
    # A previous release may predate the helper and the current policy altogether.
    with TemporaryDirectory() as folder:
        root = Path(folder)
        module = root / '.github/integrator/lifecycle.py'
        module.parent.mkdir(parents=True)
        module.write_text(git('show', workflow + ':.github/integrator/lifecycle.py') + '\n')
        sys.path.insert(0, str(module.parent))
        import lifecycle

        path = root / lifecycle.CONFIG
        path.parent.mkdir(parents=True)
        path.write_text(git('show', workflow + ':' + lifecycle.CONFIG))
        filename = lifecycle.LEGACY_GITHUB[product]
        expected = os.environ['GITHUB_REPOSITORY'] + '/.github/workflows/' + filename + '@refs/heads/main'
        if os.environ['GITHUB_WORKFLOW_REF'] != expected:
            raise ValueError('Unexpected release workflow')
        if lifecycle.publication_mode(product, lifecycle.revision_config(source, Path.cwd())) != 'automatic':
            return False

        # The integrator dispatches Lunet on a workflow edit, even without a new product
        # version. Preserve its trigger and tests but do not repackage the previous tag.
        if len(git('rev-list', '--parents', '-n', '1', source).split()) > 1:
            changes = git('diff', '--no-renames', '--name-only', '-z', source + '^1', source, '--').split('\0')
            if '.github/workflows/' + filename in changes and product not in lifecycle.affected(changes):
                return False

        # Re-read main even on an old workflow retry, as close as possible to the write.
        git('fetch', '--quiet', '--no-tags', '--no-recurse-submodules', 'origin', 'refs/heads/main')
        current = git('rev-parse', '--verify', 'FETCH_HEAD^{commit}')
        git('merge-base', '--is-ancestor', workflow, current)
        return lifecycle.publication_mode(product, lifecycle.revision_config(current, Path.cwd())) == 'automatic'


if __name__ == '__main__':
    print('publish=' + str(allowed(*sys.argv[1:])).lower())
