# Measured in this run

3 runs before the patches and 3 runs after.

| Finding | Measure | Before | After | Inside expected bounds |
|---|---|---|---|---|
| F1 | oversold | 10 | 0 | yes |
| F1 | confirmed | 20 | 10 | yes |
| F1 | stockLeft | 9 | 0 | yes |
| F2 | failed | 40 | 0 | yes |
| F2 | seconds | 16.1 to 16.9 | 4.1 to 4.8 | yes |
| F2 | paid | 80 | 120 | yes |
| F3 | sentTwice | 200 | 0 | yes |
| F3 | neverSent | 0 | 0 | yes |
| F4 | medianMs | 31.8 to 69.3 | 1.1 to 1.3 | yes |
| F4 | readsWholeTable | true | false | yes |

Tests before the patches: 5 passed, 4 failed / 5 passed, 4 failed / 5 passed, 4 failed (expected 5 passed, 4 failed).
Tests after the patches: 9 passed, 0 failed / 9 passed, 0 failed / 9 passed, 0 failed (expected 9 passed, 0 failed).

RESULT: PASS
