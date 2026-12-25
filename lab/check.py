import re, subprocess, os
from paste import *
root = os.environ['GITHUB_WORKSPACE']
git = lambda: subprocess.run(['git', 'status', '--porcelain'], cwd=root, capture_output=True, text=True).stdout
def totals(t):
    """(failed, passed), from the summary of dotnet test in a terminal or without one."""
    m = re.search(r'failed: (\d+), succeeded: (\d+)', t) or re.search(r'Failed:\s+(\d+), Passed:\s+(\d+)', t)
    return m and (int(m[1]), int(m[2]))
sh = Shell(root)
b = [x for x in fences() if x.runnable]
need(len(b) == 5, 'the README has 5 blocks with commands')
need(git() == '', 'nothing changed before the run')
out = sh.paste(b[0])
need('RESULT: PASS' in out, 'RESULT: PASS')
changed = git().splitlines(); print('\n'.join(changed))
need(len(changed) > 0 and all(' evidence/' in c for c in changed), f'the run changed {len(changed)} files, all in evidence/')
sh.paste(inline('git checkout evidence', b[0]))
need(git() == '', 'after git checkout evidence nothing is changed and no new file is left')
sh.paste(inline('node run.js down', b[0]))
sh.paste(b[1])
need(totals(sh.paste(b[2], [1, 0])) == (7, 5), '7 tests fail, 5 pass')
sh.paste(b[3])
need(totals(sh.paste(b[4])) == (0, 12), 'all 12 tests pass')
one = inline('dotnet test tests/Orders.Tests --filter F1', b[4])
for n in range(1, 7):
    failed, passed = totals(sh.paste(one.replace('F1', f'F{n}')))
    need(failed == 0 and passed >= 1, f'F{n}: {passed} passed, 0 failed')
rm = inline('docker rm -f -v pg-sample-report', b[4])
need(rm.at > one.at, 'removing the database is printed after running one test')
sh.paste(rm)
need(subprocess.run(['docker', 'ps', '-aq'], capture_output=True, text=True).stdout == '', 'no container is left')
